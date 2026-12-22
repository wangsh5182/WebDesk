(() => {
  if (window !== top || !window.chrome?.webview) return;
  const report = window.chrome.webview.postMessage.bind(window.chrome.webview);
  const messagePrefix = 'MESSAGE_PREFIX';
  const baidu = /^(www\.)?baidu\.com$/.test(location.hostname) && location.pathname === '/';
  const fieldSelector = 'input:not([type]),input:is([type=text],[type=search]),textarea,[contenteditable=true],[role=searchbox]';
  const buttonSelector = 'button,input[type=submit],input[type=image],[role=button]';
  const searchWord = /search|搜索|检索|搜尋|查詢|查询|关键词|關鍵字/i;
  const searchName = /^(q|wd|kw|query|keyword[s]?|search(term|text|query)?)$/i;
  const searchButtonName = /(?:^|[\s_-])(?:search[-_]?(?:btn|button|submit)|(?:btn|button|submit)[-_]?search)(?=$|\s)/i;
  const baiduLists = '#normalSugSearchUl,#form .bdsug ul,#form .bdsug-new ul';
  const mask = 'data-webdesktop-suppressed';
  const masked = new Map();
  const branches = new Set();
  const controls = new Map();
  const roots = new Set();
  const styles = new CSSStyleSheet();
  // Keep the original editable element and form handlers, including the site's
  // IME and suggestion logic. The desktop owns only their painted geometry.
  styles.replaceSync(`
    @layer webdesktop {
      :root {
        --wd-bar-width: min(640px, calc(100vw - 16px)) !important;
        --wd-left: calc((100vw - var(--wd-bar-width)) / 2) !important;
        --wd-button-width: min(84px, 24vw) !important;
        --wd-field-width: calc(var(--wd-bar-width) - var(--wd-button-width) - 6px) !important;
      }
      [data-webdesktop-suppressed], [data-webdesktop-suppressed] * {
        clip-path: inset(100%) !important; pointer-events: none !important;
      }
      /* Page panels must neither paint behind the field nor become the
         containing block for a fixed control when the page changes mode. */
      html, body, [data-webdesktop-branch] {
        background: transparent !important; box-shadow: none !important;
        border-color: transparent !important; outline: none !important;
        transform: none !important; translate: none !important; rotate: none !important; scale: none !important;
        filter: none !important; backdrop-filter: none !important; perspective: none !important;
        contain: none !important; container-type: normal !important; will-change: auto !important;
        animation: none !important; transition: none !important; content-visibility: visible !important;
        clip-path: none !important; clip: auto !important;
      }
      [data-webdesktop-branch]:not(html, body) { overflow: visible !important; }
      html, body { overflow: clip !important; scrollbar-width: none !important; }
      [data-webdesktop-branch]::before, [data-webdesktop-branch]::after { content: none !important; }
      [data-webdesktop-control] {
        position: fixed !important; box-sizing: border-box !important;
        inset: auto !important; left: var(--wd-left) !important; top: 0 !important;
        margin: 0 !important; min-width: 0 !important; max-width: none !important;
        min-height: 0 !important; max-height: none !important; width: var(--wd-field-width) !important;
        height: 40px !important; transform: none !important; translate: none !important;
        rotate: none !important; scale: none !important; zoom: 1 !important;
        transition: none !important; animation: none !important;
        box-shadow: none !important; filter: none !important; outline: none !important;
        pointer-events: auto !important;
        font: 16px/38px "Microsoft YaHei UI", "Segoe UI", sans-serif !important;
      }
      [data-webdesktop-control=field] {
        appearance: none !important; background: transparent !important;
        border: 1px solid transparent !important; border-radius: 6px !important;
        padding: 0 12px !important; resize: none !important; overflow: hidden !important;
        scrollbar-width: none !important;
        white-space: pre !important; overflow-wrap: normal !important; text-indent: 0 !important;
        text-align: start !important; color: white !important; caret-color: white !important;
        text-shadow: 0 0 2px #18222c, 0 1px 2px #18222c !important;
      }
      [data-webdesktop-control=field]:focus { border-color: #548cdf !important; }
      [data-webdesktop-control=field]::placeholder { opacity: 0 !important; }
      [data-webdesktop-control=button] {
        left: calc(var(--wd-left) + var(--wd-field-width) + 6px) !important;
        width: var(--wd-button-width) !important; padding: 0 !important;
        appearance: none !important; cursor: pointer !important; border-radius: 6px !important;
        border: 1px solid transparent !important; background: transparent !important;
        color: transparent !important; -webkit-text-fill-color: transparent !important;
        text-align: center !important; text-shadow: none !important;
      }
      [data-webdesktop-control=button]:focus-visible { border: 2px solid white !important; }
      [data-webdesktop-control=button] *, [data-webdesktop-control=button]::before,
       [data-webdesktop-control=button]::after {
        opacity: 0 !important; box-shadow: none !important; text-shadow: none !important; filter: none !important;
      }
      [data-webdesktop-control=row] {
        top: calc(42px + var(--wd-row) * 32px) !important; height: 32px !important;
        padding: 0 12px !important; line-height: 32px !important; overflow: hidden !important;
        border: 0 !important; background: #fff !important; color: #18222c !important;
      }
      [data-webdesktop-selected] { outline: 2px solid #467bea !important; outline-offset: -2px !important; }
    }`);
  const observer = new MutationObserver(changes => {
    for (const change of changes) {
      for (const added of change.addedNodes) discover(added);
    }
    schedule();
  });
  function watch(root) {
    if (roots.has(root)) return;
    roots.add(root);
    root.adoptedStyleSheets = [...root.adoptedStyleSheets, styles];
    observer.observe(root, {subtree:true, childList:true, attributes:true, characterData:true,
      attributeFilter:['class','style','hidden','id','role','type','name','placeholder','form','aria-label',
        'aria-controls','aria-owns','aria-expanded','aria-selected','aria-hidden','aria-activedescendant','data-key','disabled']});
  }
  function discover(node) {
    if (!node.querySelectorAll) return;
    if (node.shadowRoot) { watch(node.shadowRoot); discover(node.shadowRoot); }
    for (const child of node.querySelectorAll('*')) {
      if (child.shadowRoot) { watch(child.shadowRoot); discover(child.shadowRoot); }
    }
  }

  let timer = 0, last = null, field, submit, fallbackButton, options = [], pressedOption, selectedOption;
  let previousBaiduRows = new Map(), lastBaiduInput = '';
  let documentPrefix = '', homeUrl = '', pendingQuery = null;
  window.chrome.webview.addEventListener('message', event => {
    const message = event.data;
    if (typeof message !== 'string' || !message.startsWith(messagePrefix)) return;
    const separator = message.indexOf('|', messagePrefix.length);
    if (separator < 0) return;
    const prefix = message.slice(0, separator + 1);
    const payload = message.slice(separator + 1);
    if (payload.startsWith('h|')) {
      documentPrefix = prefix;
      homeUrl = payload.slice(2);
      last = null;
      schedule();
    } else if (prefix === documentPrefix) {
      if (payload === 'f|' && field?.isConnected) field.focus({preventScroll:true});
      if (payload.startsWith('q|')) {
        pendingQuery = payload.slice(2);
        if (field?.isConnected) restoreQuery();
        schedule();
      }
    }
  });
  function schedule() {
    if (!timer) timer = setTimeout(measure, 32);
  }
  function parent(node) { return node.parentElement || node.getRootNode().host; }
  function visible(node, requireOnscreen = true) {
    if (!node || !node.isConnected || !node.checkVisibility({checkOpacity:true, checkVisibilityCSS:true})) return false;
    const r = node.getBoundingClientRect();
    return r.width > 1 && r.height > 1 &&
      (!requireOnscreen || (r.right > 0 && r.bottom > 0 && r.left < innerWidth && r.top < innerHeight));
  }
  function rawValue(node) { return node?.value ?? node?.textContent ?? ''; }
  function value(node) { return rawValue(node).trim(); }
  function restoreQuery() {
    if (!field || pendingQuery === null) return;
    const query = pendingQuery;
    pendingQuery = null;
    if (query === rawValue(field)) return;
    if (field instanceof HTMLInputElement || field instanceof HTMLTextAreaElement) {
      const prototype = field instanceof HTMLInputElement ? HTMLInputElement.prototype : HTMLTextAreaElement.prototype;
      Object.getOwnPropertyDescriptor(prototype, 'value').set.call(field, query);
    } else {
      field.textContent = query;
    }
    field.dispatchEvent(new Event('input', {bubbles:true, composed:true}));
  }
  function scopeFor(node) { return node.form || node.closest('form, [role=search], search'); }
  function score(node) {
    if (node.disabled || node.readOnly || !visible(node)) return 0;
    if (!node.matches('input,textarea') && !node.isContentEditable) return 0;
    if (baidu && ['kw','chat-textarea'].includes(node.id)) return 10;
    if (node.type === 'search' || node.getAttribute('role') === 'searchbox') return 8;
    const scope = scopeFor(node);
    if (node.closest('search,[role=search]')) return 7;
    if (scope?.querySelector('input[type=password]')) return 0;
    const labels = [node.placeholder, node.getAttribute('aria-label'), node.title,
      ...Array.from(node.labels || [], label => label.textContent)].join(' ');
    if (searchWord.test(labels) || searchName.test(node.name) || searchName.test(node.id)) return 6;
    if (scope && /(?:search|query|find|检索|搜索)/i.test([scope.id,scope.getAttribute('action')].join(' '))) return 4;
    return 0;
  }
  function chooseSearchControls() {
    let bestField = null, bestButton = null, weight = 0;
    for (const root of roots) {
      if (root.host && !root.host.isConnected) { roots.delete(root); continue; }
      for (const node of root.querySelectorAll(fieldSelector)) {
        const rank = score(node);
        if (rank <= weight) continue;
        const button = chooseSubmit(node);
        if (!button && !scopeFor(node) && !baidu) continue;
        bestField = node;
        bestButton = button;
        weight = rank;
      }
    }
    return [bestField,bestButton];
  }
  function chooseSubmit(node) {
    const root = node.getRootNode();
    if (baidu) {
      const button = root.getElementById(node.id === 'kw' ? 'su' : 'chat-submit-button');
      if (visible(button)) return button;
    }
    const scope = scopeFor(node) || node.parentElement;
    if (!scope) return null;
    const buttons = new Set(scope.querySelectorAll(buttonSelector +
      ',:is(a,div,span):is([id*=search i],[class*=search i])'));
    if (node.form) {
      for (const b of node.form.elements) if (b.type === 'submit' || b.type === 'image') buttons.add(b);
    }
    let best = null, bestRank = 0;
    for (const b of buttons) {
      if (b === fallbackButton) continue;
      const namedButton = searchButtonName.test(b.id + ' ' + (b.getAttribute('class') || ''));
      if (!b.matches(buttonSelector) && !namedButton) continue;
      if (!visible(b) || b.form && node.form && b.form !== node.form) continue;
      const label = (b.getAttribute('aria-label') || b.textContent.trim() || b.getAttribute('title') || b.value || b.getAttribute('alt') || '').trim();
      if (/advanced|clear|cancel|setting|filter|voice|image|history|suggest|设置|清除|高级|语音|图片|历史|取消|筛选/i.test(label)) continue;
      let rank = 0;
      if (searchWord.test(label) || /^(go|find|查找|前往)$/i.test(label)) rank = b.type === 'submit' ? 3 : 2;
      else if (namedButton) rank = 2;
      else if (b.type === 'submit' && (!label || /^(submit|提交|确定|確定)$/i.test(label))) rank = 1;
      if (rank > bestRank) { best = b; bestRank = rank; }
    }
    return best;
  }
  function getFallbackButton() {
    if (!fallbackButton) {
      fallbackButton = document.createElement('button');
      fallbackButton.type = 'button';
      fallbackButton.textContent = '搜索';
      fallbackButton.addEventListener('click', () => {
        if (!field || baidu) return;
        if (field.form) field.form.requestSubmit();
        else {
          field.focus({preventScroll:true});
          for (const type of ['keydown','keypress','keyup']) {
            field.dispatchEvent(new KeyboardEvent(type, {key:'Enter',code:'Enter',bubbles:true,cancelable:true,composed:true}));
          }
        }
      });
    }
    if (!fallbackButton.isConnected) document.body.append(fallbackButton);
    return fallbackButton;
  }
  function suggestions(node) {
    if (!value(node)) return [];
    const scope = scopeFor(node);
    const root = node.getRootNode();
    const owner = node.closest('[role=combobox]') || node;
    const lists = new Set();
    for (const control of [node,owner]) {
      for (const attr of ['aria-controls','aria-owns']) {
        for (const id of (control.getAttribute(attr) || '').split(/\s+/)) {
          const list = id && root.getElementById(id);
          if (list && list !== document.body && list !== scope) lists.add(list);
        }
      }
    }
    if (scope) for (const list of scope.querySelectorAll('[role=listbox]')) lists.add(list);
    if (baidu) {
      for (const list of root.querySelectorAll(baiduLists)) lists.add(list);
    }
    const active = root.activeElement;
    if (active !== node && !node.contains(active) &&
        !Array.from(lists).some(list => list.contains(active) || pressedOption && list.contains(pressedOption))) return [];
    const rows = new Set();
    const maxRows = Math.min(32, Math.max(0, Math.floor((innerHeight - 42) / 32)));
    for (const list of lists) {
      for (const row of list.querySelectorAll('[role=option],li')) {
        if (rows.size >= maxRows) break;
        if (row.closest('[hidden],[aria-hidden=true]') || !visible(row, false)) continue;
        if (/(?:^|[\s_-])(hot|trending|history|guess|recommend|promo|sponsored|ad|direct_new|feedback|footer)(?:$|[\s_-])/i.test(row.className+' '+row.id)) continue;
        if (baidu && !row.hasAttribute('data-key') && !row.hasAttribute('data-kw') && !row.matches('.bdsug-sug,.bdsug-overflow')) continue;
        if (row.textContent.trim() && !Array.from(rows).some(outer => outer.contains(row))) rows.add(row);
      }
    }
    const items = Array.from(rows);
    if (baidu && previousBaiduRows.size) {
      if (items.some(row => previousBaiduRows.get(row) !== baiduQuery(row))) previousBaiduRows.clear();
      else return items.filter(row => baiduQuery(row).toLowerCase().includes(value(node).toLowerCase()));
    }
    return items;
  }
  function isolate(leaves) {
    const path = new Set();
    const toHide = new Set();
    if (!leaves.size) path.add(document.body);
    for (const leaf of leaves) for (let n=leaf; n; n=parent(n)) path.add(n);
    for (const branch of path) {
      if (leaves.has(branch)) continue;
      for (const child of (branch.shadowRoot || branch).children) {
        if (!path.has(child) && !child.matches('head,script,style,link,template')) toHide.add(child);
      }
    }
    for (const node of branches) {
      if (path.has(node) && !leaves.has(node)) continue;
      node.removeAttribute('data-webdesktop-branch');
      branches.delete(node);
    }
    for (const node of path) {
      if (leaves.has(node) || branches.has(node)) continue;
      node.setAttribute('data-webdesktop-branch','');
      branches.add(node);
    }
    for (const [node,hadInert] of masked) {
      if (toHide.has(node)) continue;
      node.removeAttribute(mask);
      if (!hadInert) node.removeAttribute('inert');
      masked.delete(node);
    }
    for (const node of toHide) {
      if (masked.has(node)) continue;
      masked.set(node,node.hasAttribute('inert'));
      node.setAttribute(mask,'');
      node.setAttribute('inert','');
    }
  }
  function nativeRect(node) {
    const r = node.getBoundingClientRect(), vv = window.visualViewport;
    const ox = vv?.offsetLeft || 0, oy = vv?.offsetTop || 0;
    const scale = devicePixelRatio * (vv?.scale || 1);
    let l = Math.max(ox,r.left), t = Math.max(oy,r.top);
    let h = Math.min(oy+(vv?.height || innerHeight),r.bottom), w = Math.min(ox+(vv?.width || innerWidth),r.right);
    // Account for nested scrolling panels, including partially clipped suggestion rows.
    for (let p=parent(node); p && p!==document.body; p=parent(p)) {
      const css=getComputedStyle(p), b=p.getBoundingClientRect();
      if (css.overflowX!=='visible') {l=Math.max(l,b.left);w=Math.min(w,b.right);}
      if (css.overflowY!=='visible') {t=Math.max(t,b.top);h=Math.min(h,b.bottom);}
    }
    if (w<=l || h<=t) return null;
    return [Math.floor((l-ox)*scale),Math.floor((t-oy)*scale),Math.ceil((w-ox)*scale),Math.ceil((h-oy)*scale)].join(',');
  }
  function measure() {
    timer=0;
    if (!document.body) return;
    [field,submit]=chooseSearchControls();
    restoreQuery();
    if (field && (!submit || (!value(field) && submit.matches(':disabled')))) submit=getFallbackButton();
    options=field ? suggestions(field) : [];
    if (!options.includes(selectedOption)) selectOption(null);
    const nodes=[field,submit,...options].filter(Boolean);
    for (const node of controls.keys()) {
      if (nodes.includes(node)) continue;
      node.removeAttribute('data-webdesktop-control');
      if (controls.get(node) === 'row') node.style.removeProperty('--wd-row');
      controls.delete(node);
    }
    for (const node of nodes) {
      const role = node === field ? 'field' : node === submit ? 'button' : 'row';
      if (controls.get(node) !== role) {
        node.setAttribute('data-webdesktop-control',role);
        controls.set(node,role);
      }
      if (role === 'row') {
        const index = String(options.indexOf(node));
        if (node.style.getPropertyValue('--wd-row') !== index) node.style.setProperty('--wd-row',index);
      }
    }
    const leaves=nodes.map(n => baidu && options.includes(n) ? n.querySelector('.sug-content') || n : n);
    isolate(new Set(leaves));
    const regions = nodes.map(nativeRect);
    const message = regions[0] && regions[1] ? regions.filter(Boolean).join(',') : '';
    if (documentPrefix && message !== last) { last=message; report(documentPrefix+message); }
  }

  function baiduQuery(row) {
    return (row?.dataset.key || row?.getAttribute('data-kw') || row?.querySelector('.sug-content')?.textContent || row?.textContent || '').trim();
  }
  function selectOption(row) {
    selectedOption?.removeAttribute('data-webdesktop-selected');
    selectedOption = row;
    if (row) row.setAttribute('data-webdesktop-selected','');
  }
  function openFromGesture(event, url) {
    if (!event.isTrusted) return;
    event.preventDefault();
    event.stopImmediatePropagation();
    if (url) window.open(url,'_blank');
  }
  function searchBaidu(event, query) {
    const url = query ? new URL('https://www.baidu.com/s') : null;
    if (url) url.searchParams.set('wd',query);
    openFromGesture(event,url?.href);
  }
  addEventListener('pointerdown', e => {
    pressedOption = options.find(r => e.composedPath().includes(r));
    if (baidu && pressedOption && e.button === 0) e.preventDefault();
  },true);
  for (const type of ['pointerup','pointercancel']) addEventListener(type,()=>{pressedOption=null; schedule();},true);
  addEventListener('click', e => {
    if (!field) return;
    const path=e.composedPath(), button=submit && path.includes(submit);
    if (button && !value(field)) {
      openFromGesture(e,homeUrl);
      return;
    }
    if (!baidu) return;
    const row=options.find(r=>path.includes(r));
    if (row) searchBaidu(e,baiduQuery(row));
    else if (button) searchBaidu(e,value(field));
  },true);
  addEventListener('keydown', e => {
    if (!baidu || !field || !e.composedPath().includes(field) || e.isComposing || e.keyCode===229 ||
        e.ctrlKey || e.altKey || e.shiftKey || e.metaKey) return;
    if (value(field) && (e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
      // Baidu's complete list can contain sponsored rows outside our desktop region.
      // Move the keyboard selection through exactly the completions shown on the desktop.
      e.preventDefault();
      e.stopImmediatePropagation();
      if (!options.length) return;
      const index = options.indexOf(selectedOption);
      const next = e.key === 'ArrowDown' ? (index + 1) % options.length :
        (index <= 0 ? options.length - 1 : index - 1);
      selectOption(options[next]);
    } else if (e.key === 'Enter') {
      searchBaidu(e,baiduQuery(selectedOption) || value(field));
    } else if (e.key === 'Escape') {
      selectOption(null);
    }
  },true);
  // The previous network response can still be in the DOM while Baidu fetches
  // the new suggestions. Take the snapshot before the site's own input handler.
  addEventListener('input', e => {
    selectOption(null);
    if (!field || !e.composedPath().includes(field)) return;
    if (e.isTrusted && documentPrefix) report(documentPrefix+'q|'+rawValue(field));
    if (!baidu) return;
    const query = value(field);
    if (query === lastBaiduInput) return;
    lastBaiduInput = query;
    previousBaiduRows = new Map();
    for (const list of document.querySelectorAll(baiduLists)) {
      for (const row of list.querySelectorAll('li')) previousBaiduRows.set(row, baiduQuery(row));
    }
    clearTimeout(timer);
    measure();
  }, true);
  addEventListener('submit',e=>{
    if(baidu && field && e.target===field.form) searchBaidu(e,value(field));
  },true);
  watch(document);
  discover(document);
  for (const type of ['DOMContentLoaded','load','resize','scroll','focusin','focusout','input','keyup','click',
    'transitionend','animationend','visibilitychange']) addEventListener(type,schedule,true);
  visualViewport?.addEventListener('resize',schedule);
  visualViewport?.addEventListener('scroll',schedule);
  document.fonts?.addEventListener('loadingdone',schedule);
  if (window.PerformanceObserver?.supportedEntryTypes.includes('layout-shift'))
    new PerformanceObserver(schedule).observe({type:'layout-shift'});
  schedule();
})();
