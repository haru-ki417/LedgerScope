// ファイルの読み書き・ブラウザーへの保存・キー操作（データはブラウザーの中だけで扱い、どこにも送らない）

export function download(name, mime, bytes) {
  const blob = new Blob([bytes], { type: mime });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url; a.download = name; a.rel = 'noopener';
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 30000);
}

// 文字のファイルを読む。UTF-8 として正しくなければ Shift_JIS として読む（日本の銀行の CSV は Shift_JIS が多い）
export function decodeText(bytes) {
  const u8 = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
  try {
    return new TextDecoder('utf-8', { fatal: true }).decode(u8);
  } catch {
    try { return new TextDecoder('shift_jis').decode(u8); } catch { return new TextDecoder('utf-8').decode(u8); }
  }
}

// HTML を新しいタブで開く（印刷して PDF にできる）
export function openHtml(html) {
  const url = URL.createObjectURL(new Blob([html], { type: 'text/html' }));
  const w = window.open(url, '_blank', 'noopener');
  setTimeout(() => URL.revokeObjectURL(url), 60000);
  return !!w;
}

export async function copyText(text) {
  try { await navigator.clipboard.writeText(text); return true; } catch { return false; }
}

// ブラウザーへの保存（使えない環境でも止まらないように、失敗は無視する）
export function load(key) { try { return localStorage.getItem(key); } catch { return null; } }
export function save(key, value) { try { localStorage.setItem(key, value); return true; } catch { return false; } }
export function remove(key) { try { localStorage.removeItem(key); } catch { /* なし */ } }

let keyHandler = null;
export function listenKeys(dotnet) {
  if (keyHandler) document.removeEventListener('keydown', keyHandler);
  keyHandler = e => {
    const t = e.target;
    const typing = t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.tagName === 'SELECT' || t.isContentEditable);
    const mod = e.ctrlKey || e.metaKey;
    let key = null;
    if (mod && !e.altKey) {
      const k = e.key.toLowerCase();
      if (k === 's') key = 'save';
      else if (k === 'o') key = 'open';
      else if (k === 'enter') key = 'submit';
      else if (k === 'p' && e.shiftKey) key = 'print';
    } else if (e.key === 'Escape') key = 'escape';
    else if (!typing && !e.altKey && e.key === '/') key = 'search';
    else if (!typing && !e.altKey && !e.shiftKey && /^[0-9]$/.test(e.key) && !document.querySelector('.modal')) key = 'go' + e.key;
    if (key) { if (key !== 'escape') e.preventDefault(); dotnet.invokeMethodAsync('OnKey', key); }
  };
  document.addEventListener('keydown', keyHandler);
}

export function clickElement(id) { document.getElementById(id)?.click(); }
export function focusElement(id) { const el = document.getElementById(id); if (el) { el.focus(); if (el.select) el.select(); } }
export function scrollTop() { window.scrollTo({ top: 0, behavior: 'instant' }); }
export function isNarrow() { return window.matchMedia('(max-width: 860px)').matches; }
