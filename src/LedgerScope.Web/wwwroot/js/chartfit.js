// グラフ（SVG）の文字の大きさを、画面に描かれた大きさに合わせる。
// SVG は画面の幅に合わせて縮むので、そのままだとスマホで文字が小さくなりすぎる。
// 描かれた幅から縮んだ割合を出し、文字だけを大きくする（ふつうは最大 1.8 倍）。
(function () {
  let queued = false;
  function fit() {
    queued = false;
    document.querySelectorAll('svg.chart').forEach(svg => {
      const vb = svg.viewBox && svg.viewBox.baseVal;
      const w = svg.getBoundingClientRect().width;
      if (!vb || !vb.width || !w) return;
      const cap = parseFloat(svg.getAttribute("data-fit-max") || "1.8");
      const s = Math.min(cap, Math.max(1, vb.width / w));
      svg.style.setProperty('--fs', (11 * s).toFixed(1) + 'px');
      if (s > 1.3) svg.setAttribute('data-small', ''); else svg.removeAttribute('data-small');
    });
  }
  function queue() { if (!queued) { queued = true; requestAnimationFrame(fit); } }
  window.addEventListener('resize', queue);
  new MutationObserver(queue).observe(document.documentElement, { childList: true, subtree: true });
  queue();
})();
