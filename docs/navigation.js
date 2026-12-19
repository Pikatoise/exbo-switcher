// Keep anchor navigation smooth even when native smooth scrolling is disabled.
let frame;
function stopScroll() {
  cancelAnimationFrame(frame);
}

for (const event of ['wheel', 'touchstart', 'pointerdown', 'keydown', 'popstate']) {
  window.addEventListener(event, stopScroll, { passive: true });
}

document.querySelectorAll('a[href^="#"]').forEach(link => {
  link.addEventListener('click', event => {
    if (event.button || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
    const target = document.getElementById(link.hash.slice(1));
    if (!target) return;

    event.preventDefault();
    stopScroll();
    const from = window.scrollY;
    const max = document.documentElement.scrollHeight - window.innerHeight;
    const to = link.hash === '#top' ? 0 : Math.min(max, from + target.getBoundingClientRect().top);
    const duration = Math.min(700, 360 + Math.abs(to - from) / 6);
    const start = performance.now();
    if (location.hash !== link.hash) history.pushState(null, '', link.hash);

    function scrollStep(now) {
      const t = Math.min(1, Math.max(0, (now - start) / duration));
      const progress = t * t * (3 - 2 * t);
      window.scrollTo({ top: from + (to - from) * progress, behavior: 'instant' });
      if (t < 1) {
        frame = requestAnimationFrame(scrollStep);
      } else {
        target.tabIndex = -1;
        target.focus({ preventScroll: true });
      }
    }
    frame = requestAnimationFrame(scrollStep);
  });
});
