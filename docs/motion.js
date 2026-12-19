const control = document.querySelector('#motion');
const system = matchMedia('(prefers-reduced-motion: reduce)');
const key = 'exbo-switcher.motion';
let preference;
try {
  preference = localStorage.getItem(key);
} catch {
  // Keep the switch usable when storage is blocked.
}

function updateMotion() {
  const enabled = preference == null ? !system.matches : preference === 'on';
  document.documentElement.dataset.motion = enabled ? 'on' : 'off';
  control.setAttribute('aria-checked', String(enabled));
}

control.addEventListener('click', () => {
  preference = control.getAttribute('aria-checked') === 'true' ? 'off' : 'on';
  updateMotion();
  try {
    localStorage.setItem(key, preference);
  } catch {
    // The preference applies to this page only.
  }
});
system.addEventListener('change', updateMotion);
updateMotion();
control.hidden = false;
