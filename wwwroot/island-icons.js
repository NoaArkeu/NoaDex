/* Original NoaDex woodland icons. Presentation only: values and handlers stay intact. */
(() => {
  'use strict';
  const assetRoot = new URL('./assets/icons/', document.currentScript.src);
  const sprite = new URL('noadex-icons.svg', assetRoot).href;
  const ns = 'http://www.w3.org/2000/svg';
  const marks = {
    '📦':'chest', '🗄':'chest', '⚙':'settings', '🔄':'refresh', '🧪':'flask',
    '🔎':'search', '🔍':'search', '🎮':'leaf', '📝':'journal', '🔗':'exchange',
    '📋':'copy', '⧉':'copy', '🏆':'medal', '✨':'sparkle', '✦':'sparkle', '★':'sparkle',
    '🛡':'shield', '🎨':'palette', '🎁':'gift', '⚔':'swords', '🔮':'orb', '🤖':'sprout',
    '📂':'folder', '🗂':'folder', '📥':'download', '📤':'upload', '🚀':'send', '📖':'guide',
    '➡':'arrow-right', '↗':'external', '⚒':'settings', '⚡':'leaf', '🎯':'target',
    '⏭':'next', '▶':'next', '📜':'scroll', '🌐':'globe', '⚠':'warning', '❌':'error',
    '✅':'success', '✓':'success', '✔':'success', '⏳':'hourglass', '👀':'eye',
    '♀':'female', '♂':'male', '♧':'leaf', '✿':'flower', '▦':'grid', '◉':'ball',
    '☀':'sun', '🌙':'moon', '🍃':'leaf', '🌿':'sprout', '🍀':'leaf', '🌱':'sprout',
    '⬇':'download', '⬆':'upload', '📁':'folder', '💾':'chest', '🔒':'shield', '💡':'sun',
  };
  const names = {warning:'提示', error:'失败', success:'完成', hourglass:'处理中', female:'雌性', male:'雄性', sparkle:'闪光'};
  // Include emoji sequences, variation selectors and ornamental font glyphs.
  const pattern = /(?:\p{Extended_Pictographic}(?:[\uFE0E\uFE0F]|\p{Emoji_Modifier})?(?:\u200D\p{Extended_Pictographic}(?:[\uFE0E\uFE0F]|\p{Emoji_Modifier})?)*|[✦★♧✓✔✿▦◉⧉↗▶⏭➡])/gu;
  const normal = mark => mark.replace(/[\uFE0E\uFE0F]/g, '');
  const ignored = mark => /^(?:©|®|™)$/.test(normal(mark));
  const protectedText = 'script,style,textarea,code,#showdownPreview,[contenteditable],.nd-icon';

  function icon(name, label) {
    const svg = document.createElementNS(ns, 'svg');
    svg.setAttribute('class', 'nd-icon');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('width', '24'); svg.setAttribute('height', '24');
    svg.setAttribute('focusable', 'false');
    svg.dataset.ndIcon = name;
    if (label) { svg.setAttribute('role', 'img'); svg.setAttribute('aria-label', label); }
    else svg.setAttribute('aria-hidden', 'true');
    const use = document.createElementNS(ns, 'use');
    use.setAttribute('href', sprite + '#' + name); svg.append(use);
    return svg;
  }

  function selectIcon(select) {
    if (!select) return;
    const selected = select.selectedOptions?.[0];
    const name = selected?.dataset.ndIcon;
    if (name) {
      select.dataset.ndIcon = name;
      select.style.setProperty('--nd-select-icon', `url("${new URL(name + '.svg', assetRoot).href}")`);
    } else { delete select.dataset.ndIcon; select.style.removeProperty('--nd-select-icon'); }
  }

  function text(node) {
    const parent = node.parentElement;
    if (!parent || parent.closest(protectedText) || parent.namespaceURI === ns) return;
    const value = node.data;
    const matches = [...value.matchAll(pattern)].filter(m => !ignored(m[0]));
    if (!matches.length) return;
    const option = parent.closest('option');
    if (option) {
      // Native options cannot contain SVG. Keep their submitted value exactly as it was.
      if (!option.hasAttribute('value')) option.setAttribute('value', option.value);
      option.dataset.ndIcon = marks[normal(matches[0][0])] || 'leaf';
      node.data = value.replace(pattern, m => ignored(m) ? m : '').replace(/\s{2,}/g, ' ').trim();
      selectIcon(option.closest('select'));
      return;
    }
    if (parent.closest('title')) { node.data = value.replace(pattern, m => ignored(m) ? m : ''); return; }
    const fragment = document.createDocumentFragment();
    let offset = 0;
    for (const match of matches) {
      fragment.append(value.slice(offset, match.index));
      const name = marks[normal(match[0])] || 'leaf';
      const onlyIcon = !value.replace(pattern, '').trim() && !parent.textContent.replace(pattern, '').trim();
      fragment.append(icon(name, onlyIcon ? names[name] || name : null));
      offset = match.index + match[0].length;
    }
    fragment.append(value.slice(offset)); node.replaceWith(fragment);
  }

  function decorate(root) {
    if (!root.isConnected) return;
    if (root.nodeType === Node.TEXT_NODE) { text(root); return; }
    if (root.nodeType !== Node.ELEMENT_NODE && root.nodeType !== Node.DOCUMENT_NODE) return;
    if (root.nodeType === Node.ELEMENT_NODE && (root.namespaceURI === ns || root.closest(protectedText))) return;
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT, {
      acceptNode: node => node.parentElement?.closest(protectedText) || node.parentElement?.namespaceURI === ns
        ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT
    });
    const nodes = []; while (walker.nextNode()) nodes.push(walker.currentNode);
    nodes.forEach(text);
  }

  function navigation() {
    const nav = {tabVisual:'leaf', tabRaw:'journal', tabVault:'chest', tabLan:'exchange'};
    for (const [id, name] of Object.entries(nav)) {
      const button = document.getElementById(id);
      const previous = button?.querySelector('svg');
      if (previous && previous.dataset.ndIcon !== name) previous.replaceWith(icon(name));
    }
    const toggle = document.querySelector('.theme-toggle');
    const name = document.documentElement.dataset.theme === 'dark' ? 'sun' : 'moon';
    const previous = toggle?.querySelector('svg');
    if (previous && previous.dataset.ndIcon !== name) previous.replaceWith(icon(name));
  }

  function start() {
    decorate(document.body); navigation();
    const pending = new Set(); let frame = 0;
    const flush = () => {
      frame = 0; const nodes = [...pending]; pending.clear();
      nodes.forEach(decorate); navigation();
    };
    const observer = new MutationObserver(records => {
      for (const record of records) {
        if (record.target.parentElement?.closest('.nd-icon')) continue;
        if (record.type === 'characterData') pending.add(record.target);
        else for (const node of record.addedNodes) pending.add(node);
      }
      if (pending.size && !frame) frame = requestAnimationFrame(flush);
    });
    observer.observe(document.body, {childList:true, subtree:true, characterData:true});
    document.addEventListener('change', event => { if (event.target.matches('select')) selectIcon(event.target); });
    document.documentElement.dataset.iconsReady = 'true';
  }
  window.NoaDexIcons = {create:icon, refresh:decorate};
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start, {once:true});
  else start();
})();
