"""Publish VirusTotal results for the exact ZIP and EXE shipped on GitHub."""

import hashlib
import io
import json
import os
import re
import subprocess
import time
import urllib.error
import urllib.request
import uuid
import zipfile
from pathlib import Path

LIMIT = 32_000_000
EXE = "ExboSwitcher.exe"
START = "<!-- virustotal:start -->"
END = "<!-- virustotal:end -->"


def github(path, body=None):
    args = ["gh", "api", f"repos/{os.environ['GITHUB_REPOSITORY']}/releases/{path}"]
    if body is not None:
        args.extend(["--method", "PATCH", "--input", "-"])
    return json.loads(subprocess.check_output(
        args, input=json.dumps({"body": body}).encode() if body is not None else None))


def files(release, tag):
    name = f"ExboSwitcher_{tag}.zip"
    if release["draft"] or release["tag_name"] != tag:
        raise ValueError("Expected a published release for the requested tag")
    asset, = [a for a in release["assets"] if a["name"] == name and a["state"] == "uploaded"]
    if not 0 < asset["size"] <= LIMIT:
        raise ValueError("Unexpected ZIP size")
    archive = subprocess.check_output([
        "gh", "release", "download", tag, "--pattern", name, "--output", "-"])
    if "sha256:" + hashlib.sha256(archive).hexdigest() != asset["digest"]:
        raise ValueError("GitHub asset digest mismatch")
    with zipfile.ZipFile(io.BytesIO(archive)) as z:
        if sorted(z.namelist()) != sorted(Path("build/runtime-files.txt").read_text().splitlines()):
            raise ValueError("Unexpected archive contents")
        if not 0 < z.getinfo(EXE).file_size <= LIMIT:
            raise ValueError("Unexpected executable size")
        result = {name: archive, EXE: z.read(EXE)}
    for filename, data in result.items():
        match = re.search(r"(?im)^([a-f0-9]{64})[ \t]+\*?" + re.escape(filename) + r"\s*$",
                          release["body"] or "")
        if match and match[1].lower() != hashlib.sha256(data).hexdigest():
            raise ValueError(f"Release checksum mismatch for {filename}")
    return result


class VirusTotal:
    def __init__(self):
        self.key = os.environ["VIRUSTOTAL_API_KEY"].strip()
        if not self.key:
            raise ValueError("Missing VIRUSTOTAL_API_KEY")
        self.next_request = 0

    def request(self, path, data=None, content_type=None):
        headers = {"x-apikey": self.key, "Accept": "application/json"}
        if content_type:
            headers["Content-Type"] = content_type
        req = urllib.request.Request("https://www.virustotal.com/api/v3/" + path, data, headers)
        for attempt in range(4):
            time.sleep(max(0, self.next_request - time.monotonic()))
            self.next_request = time.monotonic() + 16
            try:
                with urllib.request.urlopen(req, timeout=90) as response:
                    return json.load(response)["data"]
            except urllib.error.HTTPError as error:
                if error.code == 404 and path.startswith("files/"):
                    return None
                if error.code not in (429, 500, 502, 503, 504) or attempt == 3:
                    raise
                print(f"VirusTotal HTTP {error.code}, retrying in 60 seconds")
                self.next_request = time.monotonic() + 60

    def scan(self, payloads):
        reports = {}
        pending = {}
        for name, data in payloads.items():
            digest = hashlib.sha256(data).hexdigest()
            print(f"Checking {name} ({digest})")
            report = self.request("files/" + digest)
            stats = report and report["attributes"].get("last_analysis_stats")
            if stats and sum(stats.values()):
                print(f"Found existing report for {name}")
                reports[name] = (digest, stats)
                continue
            boundary = uuid.uuid4().hex
            body = (f'--{boundary}\r\nContent-Disposition: form-data; name="file"; '
                    f'filename="{name}"\r\nContent-Type: application/octet-stream\r\n\r\n').encode()
            body += data + f"\r\n--{boundary}--\r\n".encode()
            analysis = self.request("files", body, f"multipart/form-data; boundary={boundary}")
            pending[name] = (digest, analysis["id"])
            print(f"Submitted {name}")

        deadline = time.monotonic() + 900
        while pending:
            for name, (digest, analysis_id) in list(pending.items()):
                if time.monotonic() > deadline:
                    raise TimeoutError("VirusTotal analysis still pending. Rerun this workflow later.")
                analysis = self.request("analyses/" + analysis_id)["attributes"]
                print(f"{name}: {analysis['status']}")
                if analysis["status"] == "completed":
                    reports[name] = (digest, analysis["stats"])
                    del pending[name]
        return [reports[name] for name in payloads]

def format_reports(reports):
    links = []
    flagged = False
    for label, (digest, stats) in zip(("ZIP", "EXE"), reports, strict=True):
        detections = stats["malicious"] + stats["suspicious"]
        total = sum(stats.get(key, 0) for key in ("malicious", "suspicious", "undetected", "harmless"))
        if not total:
            raise ValueError(f"No engine verdicts available for {label}")
        flagged |= detections > 0
        link = f"https://www.virustotal.com/gui/file/{digest}"
        links.append(f'<a href="{link}">{label} ({detections}/{total})</a>')
    return '<p align="center">🛡️ VirusTotal · ' + " · ".join(links) + "</p>", flagged


def update_block(text, line):
    block = f"{START}\n{line}\n{END}"
    if START not in text and END not in text:
        return text.rstrip() + "\n\n" + block + "\n"
    if text.count(START) != 1 or text.count(END) != 1 or text.index(START) >= text.index(END):
        raise ValueError("Malformed VirusTotal section")
    return text[:text.index(START)] + block + text[text.index(END) + len(END):]


def update_links(text, tag, reports, *, site):
    # Only replace references to the version advertised by the download button.
    download = re.search(r'/releases/download/(v\d+\.\d+\.\d+)/ExboSwitcher_\1\.zip"', text)
    if not download:
        raise ValueError("Missing versioned download URL")
    previous = download[1]
    text = re.sub(re.escape(previous) + r'(?!\d|\.\d)', tag, text)
    if not site:
        if START not in text or END not in text:
            raise ValueError("Missing VirusTotal markers")
        return update_block(text, format_reports(reports)[0])

    version = f'"softwareVersion": "{previous[1:]}"'
    if text.count(version) != 1:
        raise ValueError("Expected one matching softwareVersion")
    text = text.replace(version, f'"softwareVersion": "{tag[1:]}"')
    for label, (digest, _) in zip(("ZIP", "EXE"), reports, strict=True):
        pattern = rf'(https://www\.virustotal\.com/gui/file/)[a-f0-9]{{64}}(?=">{label}\b)'
        text, count = re.subn(pattern, lambda match: match[1] + digest, text)
        if count != 1:
            raise ValueError(f"Expected one VirusTotal link for {label}")
    return text


def main():
    tag = os.environ["RELEASE_TAG"]
    if not re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+", tag):
        raise ValueError("Expected a stable tag such as v1.0.1")
    release = github("tags/" + tag)
    if release["prerelease"]:
        print("Skipping prerelease")
        return
    payloads = files(release, tag)
    reports = VirusTotal().scan(payloads)
    line, flagged = format_reports(reports)
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
        print(f"### {tag}\n\n{line}\n\nCounts include malicious and suspicious verdicts.", file=summary)
    if flagged:
        print("::warning::VirusTotal reported detections. Review both reports in the job summary.")

    current = github(str(release["id"]))
    if files(current, tag) != payloads:
        raise ValueError("Release assets changed during scanning")
    body = current["body"] or ""
    updated = update_block(body, line)
    if updated != body:
        github(str(current["id"]), body=updated)

    if github("latest")["id"] == release["id"]:
        paths = ["README.md", "README.en.md", "docs/index.html", "docs/en/index.html"]
        for path in paths:
            doc = Path(path)
            text = doc.read_text(encoding="utf-8")
            doc.write_text(update_links(text, tag, reports, site=doc.suffix == ".html"), encoding="utf-8")
        subprocess.run(["git", "add", "--", *paths], check=True)
        if subprocess.run(["git", "diff", "--cached", "--quiet"]).returncode == 1:
            subprocess.run(["git", "-c", "user.name=github-actions[bot]", "-c",
                            "user.email=41898282+github-actions[bot]@users.noreply.github.com",
                             "commit", "-m", f"Update downloads and VirusTotal reports for {tag}"], check=True)
            subprocess.run(["git", "push", "origin", "HEAD:main"], check=True)
        # Token pushes do not trigger Pages. Also rebuild on retries after a failed request.
        subprocess.run(["gh", "api", "--method", "POST",
                        f"repos/{os.environ['GITHUB_REPOSITORY']}/pages/builds"], check=True)
    if flagged:
        raise SystemExit("VirusTotal reported detections. See the published reports.")


if __name__ == "__main__":
    main()
