(function () {
  'use strict';
  const dual = '双屏 4K';
  const categories = ['全部', dual, '风景', '抽象', '系统', '我的', '收藏'];
  const styles = ['暗黑极简', '赛博朋克', '自然风景', '太空宇宙', '程序员'];
  const fits = {fill:'填充', fit:'适应', stretch:'拉伸', center:'居中', tile:'平铺', span:'跨屏'};
  const iconFor = (name, size = 16) => icon(name, size);
  const storageKey = 'orbitdesk.wallpaper.favorites';
  const escapeText = value => esc(String(value || ''));
  let pane, data, modal, tab = '全部', style = '', query = '', pending = 0, busy = false, favorites;
  try { favorites = new Set(JSON.parse(localStorage.getItem(storageKey) || '[]')); }
  catch { favorites = new Set(); }

  function heart(id) {
    const on = favorites.has(id);
    const label = on ? '取消收藏' : '收藏壁纸';
    return '<button class="ga-heart ib" data-love="' + id + '" title="' + label + '" aria-label="' + label +
      '" aria-pressed="' + on + '">' + iconFor('heart', 16) + '</button>';
  }
  function toggleFavorite(id) {
    if (favorites.has(id)) favorites.delete(id); else favorites.add(id);
    try { localStorage.setItem(storageKey, JSON.stringify([...favorites])); }
    catch { toast('此设备暂时无法保存收藏'); }
    if (modal && modal.open) modal.querySelector('.ga-heart').outerHTML = heart(id);
    if (pane && pane.isConnected) {
      if (tab === '收藏') drawCards();
      else {
        const target = pane.querySelector('[data-love="' + id + '"]');
        if (target) {
          const focused = document.activeElement === target;
          target.outerHTML = heart(id);
          if (focused) pane.querySelector('[data-love="' + id + '"]').focus({preventScroll:true});
        }
      }
    }
  }
  function filtered() {
    const terms = query.trim().toLowerCase().replace(/×/g,'x').split(/\s+/);
    return data.items.filter(p => {
      if (tab !== '全部' && tab !== p.category && !(tab === '收藏' && favorites.has(p.id))) return false;
      if (tab === dual && style && p.style !== style) return false;
      const haystack = [p.name, p.width + 'x' + p.height, p.category, p.style,
        p.panorama ? '双屏4K 32:9 全景 跨屏 3840x2160' : ''].join(' ').toLowerCase();
      return terms.every(t => haystack.includes(t));
    }).sort((a, b) => Number(!!b.panorama) - Number(!!a.panorama));
  }
  function card(p) {
    const activeScreens = (data.displays || []).filter(m => m.current === p.id);
    const current = activeScreens.length || p.id === data.current;
    const where = activeScreens.length === 1 && data.displays.length === 2 ? activeScreens[0].label : '当前壁纸';
    const wide = !!p.panorama;
    const label = escapeText(p.name);
    const size = p.width + ' × ' + p.height;
    const active = current ? '<span class="ga-flag" aria-label="当前壁纸">' + iconFor('check', 13) + escapeText(where) + '</span>' : '';
    const info = wide ? '<span class="ga-genre">' + escapeText(p.style || dual) + '</span>' : '';
    return '<article class="ga-photo' + (current ? ' ga-current' : '') + (wide ? ' ga-panorama' : '') + '">' +
      '<button class="ga-cover" data-preview="' + p.id + '" title="预览 ' + label + ' · ' + size + '">' +
        '<img draggable="false" alt="" loading="lazy" src="' + p.thumb + '">' +
        '<span class="ga-caption">' + (wide ? active : '') + '<b class="ellip">' + label + '</b>' + info +
        '<small>' + size + '</small></span>' + (wide ? '' : active) +
      '</button>' + heart(p.id) + '</article>';
  }
  function empty(text, action, label, glyph) {
    return '<div class="ga-empty">' + iconFor(glyph, 30) + '<span>' + escapeText(text) +
      '</span><button class="btn" data-ga="' + action + '">' + label + '</button></div>';
  }
  function drawCards(reset) {
    if (!pane || !pane.isConnected || !data) return;
    const list = filtered();
    const grid = pane.querySelector('.ga-grid');
    pane.querySelector('.ga-count').textContent = list.length + ' 张';
    pane.querySelector('[data-ga="restore"]').disabled = busy || !data.canRestore;
    pane.querySelector('[data-ga="import"]').disabled = busy;
    const plan = pane.querySelector('[data-ga="plan"]');
    plan.disabled = busy;
    plan.classList.toggle('ga-running', data.plan.enabled);
    plan.querySelector('span').textContent = data.plan.enabled ? (data.plan.waitingForScreens ? '等待双屏' : '轮换中') : '轮换与双屏';
    plan.title = data.plan.enabled ? '管理当前轮换计划' : '定时更换壁纸或给两台显示器分别选图';
    pane.querySelectorAll('[data-tab]').forEach(el => el.setAttribute('aria-pressed', String(el.dataset.tab === tab)));
    pane.querySelector('.ga-styles').hidden = tab !== dual;
    pane.querySelectorAll('[data-style]').forEach(el => el.setAttribute('aria-pressed', String(el.dataset.style === style)));
    if (list.length) {
      const panoramas = list.filter(p => p.panorama);
      grid.innerHTML = (panoramas.length ? '<div class="ga-panoramas">' + panoramas.map(card).join('') + '</div>' : '') +
        list.slice(panoramas.length).map(card).join('');
    } else if (query.trim()) grid.innerHTML = empty('没有找到符合条件的壁纸', 'clear', '清除搜索', 'search');
    else if (tab === '收藏') grid.innerHTML = empty('点击壁纸上的爱心，收藏喜欢的图片', 'all', '浏览图库', 'heart');
    else if (tab === '我的') grid.innerHTML = empty('导入 JPG、PNG 或 BMP 图片，原文件会保留', 'import', '导入图片', 'image-plus');
    else grid.innerHTML = empty('这个分类还没有图片', 'all', '查看全部', 'images');
    if (reset) grid.scrollTop = 0;
  }
  async function refresh() {
    const request = ++pending;
    const result = await rpc('wall.list', {});
    if (request !== pending) return false;
    data = result;
    drawCards();
    return true;
  }
  async function change(command, args) {
    if (busy) return;
    busy = true;
    drawCards();
    try {
      const result = await rpc(command, args || {});
      if (!result) return;
      if (command === 'wall.import') {
        if (!(await refresh()) || !pane || !pane.isConnected) return;
        const p = data.items.find(item => item.id === result);
        if (!p) { toast('已导入图片'); return; }
        tab = p.custom ? '我的' : '全部';
        query = pane.querySelector('input').value = '';
        drawCards(true);
        showPreview(p, filtered());
      } else {
        if (modal && modal.open) modal.close();
        if (command === 'wall.delete') {
          if (favorites.has(args.id)) toggleFavorite(args.id);
          toast('已从图库移除，原文件仍保留');
        }
        await refresh();
        if (command === 'wall.restore') toast('已恢复上一张壁纸');
        if (command === 'wall.apply') {
          if (data.canRestore) toast('已设为桌面壁纸', '恢复上一张', () => change('wall.restore'));
          else toast('已设为桌面壁纸');
        }
      }
    } catch (err) {
      if (modal && modal.open) {
        modal.querySelector('.ga-confirm').hidden = true;
        modal.querySelector('.ga-alert').textContent = err.message;
      } else toast(err.message);
    } finally {
      busy = false;
      if (modal && modal.open) modal.querySelectorAll('button,select').forEach(el => el.disabled = false);
      if (pane && pane.isConnected) {
        pane.querySelector('[data-ga="import"]').disabled = false;
        pane.querySelector('[data-ga="plan"]').disabled = !data;
        pane.querySelector('[data-ga="restore"]').disabled = !data || !data.canRestore;
      }
    }
  }
  function render(root,openRotation=false) {
    const view = document.createElement('section');
    pane = view;
    view.className = 'ga-view';
    view.innerHTML = '<div class="page-h"><h1>壁纸图库</h1><span class="ga-count"></span><div class="spacer"></div>' +
      '<button class="btn" data-ga="plan" disabled>' + iconFor('repeat-2') + '<span>轮换与双屏</span></button>' +
      '<button class="btn" data-ga="restore" title="恢复上次在此应用壁纸前的图片与显示方式" disabled>' + iconFor('undo-2') + '恢复上一张</button>' +
      '<button class="btn primary" data-ga="import" title="批量导入 JPG、PNG 或 BMP 图片">' + iconFor('image-plus') + '导入图片</button></div>' +
      '<div class="ga-tools"><div class="ga-tabs">' + categories.map(name =>
        '<button data-tab="' + name + '" aria-pressed="' + (name === tab) + '">' +
      (name === '收藏' ? iconFor('heart', 14) : name === dual ? iconFor('columns-2', 14) : '') + name + '</button>').join('') +
      '</div><label class="ga-search">' + iconFor('search', 15) +
      '<input type="search" aria-label="搜索壁纸或风格" placeholder="搜索壁纸或风格" value="' + escapeText(query) + '"></label></div>' +
      '<div class="ga-styles" role="group" aria-label="双屏壁纸风格" hidden>' + ['', ...styles].map(s =>
        '<button data-style="' + s + '" aria-pressed="' + (s === style) + '">' + (s || '全部风格') + '</button>').join('') +
      '<span>每屏 3840 × 2160</span></div>' +
      '<div class="ga-grid">' + '<div class="ga-loading"></div>'.repeat(9) + '</div>';
    root.replaceChildren(view);
    const search = view.querySelector('input');
    search.oninput = () => { query = search.value; drawCards(true); };
    view.onclick = event => {
      const b = event.target.closest('button');
      if (!b) return;
      const d = b.dataset;
      if (d.tab) { tab = d.tab; style = ''; drawCards(true); }
      if (d.style !== undefined) { style = d.style; drawCards(true); }
      if (d.love) toggleFavorite(d.love);
      if (d.preview && data && !busy) showPreview(data.items.find(item => item.id === d.preview), filtered());
      if (d.ga === 'import') change('wall.import');
      if (d.ga === 'plan' && data && !busy) showPlan();
      if (d.ga === 'restore') change('wall.restore');
      if (d.ga === 'retry') render(root);
      if (d.ga === 'all' || d.ga === 'clear') {
        query = search.value = '';
        if (d.ga === 'all') tab = '全部';
        drawCards(true);
      }
    };
    if (data) drawCards();
    refresh().then(ok=>{
      if(ok && openRotation===true && pane===view && view.isConnected && !document.querySelector('dialog[open]'))showPlan();
    }).catch(err => {
      if (pane !== view || !view.isConnected) return;
      view.querySelector('.ga-grid').innerHTML = empty(err.message, 'retry', '重新加载', 'image-off');
    });
  }
  function showPreview(start, targets) {
    if (!start || (modal && modal.open)) return;
    const dlg = document.createElement('dialog');
    modal = dlg;
    dlg.className = 'ga-preview';
    dlg.setAttribute('aria-label', '预览桌面壁纸');
    dlg.innerHTML = '<div class="ga-preview-head"><span class="ga-position"></span>' +
      '<button class="ga-guide" data-ga="guide" aria-pressed="true" title="预览两块屏幕的分界，壁纸文件不含此线" hidden>' +
      iconFor('columns-2', 15) + '分屏线</button>' +
      '<button class="ga-cross ib" title="关闭 (Esc)" aria-label="关闭预览" data-ga="close" autofocus>' + iconFor('x', 19) + '</button></div>' +
      '<div class="ga-picture" role="img"></div>' +
      (targets.length > 1 ? '<button class="ga-prev ib" data-ga="prev" title="上一张 (←)">' + iconFor('chevron-left', 22) + '</button>' +
        '<button class="ga-next ib" data-ga="next" title="下一张 (→)">' + iconFor('chevron-right', 22) + '</button>' : '') +
      '<div class="ga-footer"><div class="ga-info"><strong class="ellip"></strong><small></small></div>' +
      '<span class="ga-like"></span><button class="ib ga-discard" data-ga="remove" title="从图库移除">' + iconFor('trash-2') + '</button>' +
      '<select title="图片显示方式" aria-label="图片显示方式">' + Object.entries(fits).map(([val, label]) =>
        '<option value="' + val + '">' + label + '</option>').join('') + '</select>' +
      '<button class="btn primary" data-ga="apply" title="应用到所有显示器">' + iconFor('monitor') + '设为桌面壁纸</button></div>' +
      '<div class="ga-alert" role="alert"></div><div class="ga-confirm" hidden><span>从图库移除这张图片？原文件会保留。</span>' +
      '<button class="btn" data-ga="cancel">取消</button><button class="btn danger" data-ga="delete">确认移除</button></div>';
    const find = selector => dlg.querySelector(selector);
    const fit = find('select');
    const image = find('.ga-picture');
    const ask = find('.ga-confirm');
    const msg = find('.ga-alert');
    const guide = find('.ga-guide');
    const screenRatio = Math.min(2.6, Math.max(1.12, screen.width / screen.height));
    const preferred = {panorama:'span', regular:Object.hasOwn(fits, data.currentFit) ? data.currentFit : 'fill'};
    let p, previewRequest = 0, showGuide = true;
    function position() {
      const span = fit.value === 'span';
      dlg.style.setProperty('--ga-ratio', span ? 32 / 9 : screenRatio);
      dlg.classList.toggle('ga-spanning', span);
      guide.hidden = !span;
      guide.setAttribute('aria-pressed', String(showGuide));
      image.classList.toggle('ga-divided', span && showGuide);
      const scale = window.devicePixelRatio || 1;
      const original = (100 * p.width / (screen.width * scale)) + '% auto';
      image.style.backgroundSize = {fit:'contain', fill:'cover', stretch:'100% 100%', tile:original, center:original, span:'cover'}[fit.value];
      image.style.backgroundRepeat = fit.value === 'tile' ? 'repeat' : 'no-repeat';
      image.style.backgroundPosition = fit.value === 'tile' ? 'left top' : 'center';
      find('.ga-position').textContent = span ? '双屏预览 · 32∶9' : '应用范围 · 所有显示器';
    }
    function load(next) {
      const serial = ++previewRequest;
      p = next;
      fit.value = preferred[p.panorama ? 'panorama' : 'regular'];
      msg.textContent = '';
      ask.hidden = true;
      image.style.backgroundImage = 'url("' + p.thumb + '")';
      image.setAttribute('aria-label', p.name);
      position();
      find('strong').textContent = find('strong').title = p.name;
      find('small').textContent = [p.width + ' × ' + p.height, p.style || p.category,
        p.id === data.current ? '当前壁纸' : ''].filter(Boolean).join('  ·  ');
      find('.ga-like').innerHTML = heart(p.id);
      find('.ga-discard').hidden = !p.custom;
      rpc('wall.preview', {id:p.id}).then(url => {
        if (dlg.open && serial === previewRequest) image.style.backgroundImage = 'url("' + url + '")';
      }).catch(err => { if (dlg.open && serial === previewRequest) msg.textContent = err.message; });
    }
    function step(direction) {
      const next = (targets.findIndex(item => item.id === p.id) + direction + targets.length) % targets.length;
      load(targets[next]);
    }
    fit.onchange = () => { preferred[p.panorama ? 'panorama' : 'regular'] = fit.value; position(); };
    dlg.onkeydown = e => {
      if (busy) { e.preventDefault(); return; }
      if (e.key === 'Escape' && !ask.hidden) {
        e.preventDefault(); ask.hidden = true; find('.ga-discard').focus(); return;
      }
      if (e.target !== fit && ask.hidden && ['ArrowLeft','ArrowRight'].includes(e.key) && targets.length > 1) {
        e.preventDefault();
        if (!e.repeat) step(e.key === 'ArrowLeft' ? -1 : 1);
      }
    };
    dlg.onclick = e => {
      if (busy) return;
      if (e.target === dlg) {
        const rect = dlg.getBoundingClientRect();
        if (e.clientX < rect.left || e.clientX > rect.right || e.clientY < rect.top || e.clientY > rect.bottom) dlg.close();
      }
      const b = e.target.closest('button');
      if (!b) return;
      const d = b.dataset;
      if (d.ga === 'guide') { showGuide = !showGuide; position(); }
      if (d.love) toggleFavorite(d.love);
      if (d.ga === 'close') dlg.close();
      if (d.ga === 'prev' || d.ga === 'next') step(d.ga === 'prev' ? -1 : 1);
      if (d.ga === 'remove') { ask.hidden = false; find('[data-ga="cancel"]').focus(); }
      if (d.ga === 'cancel') { ask.hidden = true; find('.ga-discard').focus(); }
      if (d.ga === 'apply' || d.ga === 'delete') {
        dlg.querySelectorAll('button,select').forEach(el => el.disabled = true);
        change(d.ga === 'apply' ? 'wall.apply' : 'wall.delete', {id:p.id,fit:fit.value});
      }
    };
    dlg.onclose = () => { if (modal === dlg) modal = null; dlg.remove(); };
    document.body.appendChild(dlg);
    load(start);
    dlg.showModal();
  }
  function showPlan() {
    if (document.querySelector('dialog[open]')) return;
    const pictures = data.items, current = data.plan, screens = data.displays || [];
    if (!pictures.length) { toast('请先导入壁纸'); return; }
    const dialog = document.createElement('dialog');
    dialog.className = 'od-modal ga-plan';
    dialog.setAttribute('aria-label', '轮换与双屏');
    const display = (n) => screens[n]?.label || (n === 0 ? '左屏' : '右屏');
    const currentList = filtered();
    const regular = pictures.filter(p => !p.panorama);
    const byId = new Map(pictures.map(p => [p.id,p]));
    const source = currentList.length ? currentList : pictures;
    const pick = (list,n) => (list.length ? list[n%list.length] : pictures[n%pictures.length]).id;
    const startLayout = !source[0]?.panorama || screens.length !== 2 ? 'fill' : 'span';
    const initial = () => [0,1].map(i => ({at:i ? '18:00' : '07:00', first:pick(source,i),second:pick(regular,i+1)}));
    const saved = current.rows.length > 0;
    const defaults = saved ? current.rows.map((r,i) => ({...r, at:r.at || (i ? '18:00' : '07:00'), second:r.second || pick(regular,i+1)})) : initial();
    const interval = defaults.map(r=>({...r}));
    const daily = saved && current.kind==='daily' ? defaults : defaults.slice(0,2);
    const pair = [{first:screens[0]?.current || pick(regular,0),second:screens[1]?.current || pick(regular,1)}];
    const drafts = {interval,daily,pair};
    let kind = current.kind, layout = saved ? current.layout : startLayout, minutes = current.minutes || 60;
    let saving = false;
    const q = sel => dialog.querySelector(sel);
    const text = (name) => ({interval:'定时轮换',daily:'按时段',pair:'双屏独立'})[name];
    const status = !current.enabled ? '尚未启用自动轮换' : current.waitingForScreens ? '正在等待双屏重新连接' :
      (current.kind === 'daily' ? '按时段' : '每 '+current.minutes+' 分钟')+' · 下次 '+current.next;
    dialog.innerHTML = `
      <div class="row modal-head"><h2>轮换与双屏</h2><div class="spacer"></div>
      <button type="button" class="ib" aria-label="关闭" data-act="close">${iconFor('x',19)}</button></div>
      <div class="ga-plan-state row ${current.enabled?'on':''}"><i></i><span>${escapeText(status)}</span><div class="spacer"></div>
      ${current.enabled?'<button data-act="stop">停用轮换</button>':''}</div>
      <div class="ga-plan-tabs">${Object.keys(drafts).map((k,i)=>`<button data-kind="${k}">${iconFor(['timer','clock','columns-2'][i])}${text(k)}</button>`).join('')}</div>
      <div class="ga-plan-fields"></div>
      <div class="ga-plan-list"></div>
      <div class="ga-plan-tools row"></div>
      <div class="ga-plan-footer row"><div class="ga-plan-note"></div>
      <button class="btn" data-act="close">取消</button><button class="btn primary" data-act="start"></button></div>`;
    const list = q('.ga-plan-list');
    const two = () => kind === 'pair' || layout === 'pair';
    const setNote = (message) => {
      const note = q('.ga-plan-note');
      note.classList.toggle('error',!!message);
      note.textContent = message || (kind === 'pair' ?
        '左右两屏分别填充图片。'+(current.enabled?'现有轮换计划仍会继续。':'只应用一次，不开启轮换。') :
        (kind === 'daily'?'每天按时间自动切换，最后一个时段延续至次日。':'立即应用第一组，按列表顺序循环。')+'需保持 OrbitDesk 运行。');
    };
    function select(id,slot,index) {
      const pic = byId.get(id);
      const name = two() ? display(slot==='first'?0:1) : '壁纸';
      return `<div class="ga-plan-choice"><div class="ga-plan-thumb">${pic?`<img src="${pic.thumb}" alt="" loading="lazy">`:''}</div>
        <select data-slot="${slot}" aria-label="第 ${index+1} 组${escapeText(name)}">
        ${!pic?'<option value="">图片已移除，请重新选择</option>':''}
        ${pictures.map(p=>`<option value="${p.id}" ${p.id===id?'selected':''}>${escapeText(p.name)} · ${escapeText(p.style||p.category)}</option>`).join('')}
        </select></div>`;
    }
    function rows(reset = false) {
      const old = list.scrollTop;
      list.classList.toggle('pair-mode',kind==='pair');
      list.innerHTML = drafts[kind].map((r,i)=>`<div class="ga-plan-entry" data-index="${i}">
        ${kind==='daily'?`<input type="time" aria-label="第 ${i+1} 个时段开始时间" data-slot="at" value="${escapeText(r.at)}">`:
          kind==='interval'?`<small>${String(i+1).padStart(2,'0')}</small>`:''}
        ${select(r.first,'first',i)}
        ${two()?select(r.second,'second',i):''}
        ${kind==='pair'?'':`<div class="ga-plan-actions">${kind==='interval'?`<button class="ib" data-act="up" title="上移" ${i===0?'disabled':''}>${iconFor('arrow-up')}</button>`:''}
        <button class="ib" data-act="remove" title="移除这一组">${iconFor('x')}</button></div>`}</div>`).join('') || '<div class="ga-plan-zero">添加至少两组壁纸即可开启轮换</div>';
      list.scrollTop = reset ? 0 : old;
      const browseLabel = currentList.length ? '加入当前筛选的 '+currentList.length+' 张' : '';
      q('.ga-plan-tools').innerHTML = kind==='pair' ? `<button data-act="swap">${iconFor('arrow-left-right')}交换两屏</button>` :
        `<button data-act="add">${iconFor('plus')}添加一组</button>
        ${kind==='interval'&&browseLabel?`<button data-act="all">${browseLabel}</button>`:''}
        <div class="spacer"></div><span>${drafts[kind].length} 组</span><button data-act="clear">清空列表</button>`;
    }
    function renderPlan(){
      dialog.querySelectorAll('[data-kind]').forEach(b=>b.setAttribute('aria-pressed',String(kind===b.dataset.kind)));
      const disabled = (two() || layout==='span') && screens.length!==2;
      q('.ga-plan-fields').innerHTML = (kind==='pair'?'':`
        <div class="ga-plan-settings row"><span>显示方式</span>
        <select class="ga-plan-layout" aria-label="显示方式">${Object.entries({span:'双屏跨屏',pair:'双屏独立',fill:'所有屏幕同图'}).map(([val,title])=>
          `<option value="${val}" ${val===layout?'selected':''}>${title}</option>`).join('')}</select>
        <div class="spacer"></div>${kind==='interval'?`<span>每</span><input type="number" min="1" max="1440" step="1" value="${minutes}" aria-label="轮换间隔分钟"><span>分钟切换</span>`:'<span>按本地时间生效</span>'}</div>`) +
        (two()?`<div class="ga-plan-screens">${[0,1].map(i=>`<span>${iconFor('monitor',14)}${escapeText(display(i))} ${screens[i]?screens[i].width+' × '+screens[i].height:''}</span>`).join('')}</div>`:'');
      q('[data-act=start]').disabled=disabled;
      q('[data-act=start]').textContent=kind==='pair'?'应用到双屏':current.enabled?'更新并应用':'启用并应用';
      rows(true);
      setNote(disabled?'未检测到两台扩展显示器，请检查连接或改用同图。':'');
    }
    function updateInput(e) {
      const input=e.target;
      if(input.type==='number'){minutes=Number(input.value);return;}
      if(input.classList.contains('ga-plan-layout')){layout=input.value;renderPlan();return;}
      const row = input.closest('[data-index]');
      if(!row || !input.dataset.slot)return;
      drafts[kind][Number(row.dataset.index)][input.dataset.slot]=input.value;
      if(input.tagName==='SELECT') {
        const p=byId.get(input.value);
        input.previousElementSibling.innerHTML=p?`<img src="${p.thumb}" alt="">`:'';
      }
    }
    dialog.oninput=updateInput;
    async function submit(stop){
      if(saving)return;
      const chosen=drafts[kind];
      const spec={kind,layout,minutes:kind==='interval'?minutes:60,rows:chosen};
      if(!stop && kind==='interval' && (!Number.isInteger(minutes)||minutes<1||minutes>1440)){setNote('请输入 1 至 1440 的整数分钟。');return;}
      if(!stop && chosen.some(r=>!byId.has(r.first)||(two()&&!byId.has(r.second)))){setNote('请重新选择列表中缺失的图片。');return;}
      saving=true;
      const action=stop?'wall.planStop':kind==='pair'?'wall.pair':'wall.planStart';
      const disabled=[...dialog.querySelectorAll('button,input,select')].filter(el=>!el.disabled);
      disabled.forEach(b=>b.disabled=true);
      try{
        await rpc(action,stop?{}:kind==='pair'?chosen[0]:{spec:JSON.stringify(spec)});
        dialog.close();
        toast(stop?'已停用轮换，保留当前壁纸':kind==='pair'?'已分别应用两屏壁纸':'轮换计划已启用');
        await refresh();
      }catch(err){
        if(dialog.open)setNote(err.message);else toast(err.message);
      }finally{saving=false;disabled.forEach(b=>b.disabled=false);}
    }
    dialog.onclick = e => {
      const b=e.target.closest('button');
      if(!b||saving)return;
      const act=b.dataset.act;
      if(b.dataset.kind){kind=b.dataset.kind;renderPlan();return;}
      if(act==='close'){dialog.close();return;}
      if(act==='start'||act==='stop'){submit(act==='stop');return;}
      const chosen=drafts[kind], index=Number(b.closest('[data-index]')?.dataset.index);
      if(act==='swap'){[pair[0].first,pair[0].second]=[pair[0].second,pair[0].first];}
      if(act==='clear')chosen.length=0;
      if(act==='remove')chosen.splice(index,1);
      if(act==='up'&&index>0)[chosen[index-1],chosen[index]]=[chosen[index],chosen[index-1]];
      if(act==='add'){
        if(chosen.length>=100){setNote('一个计划最多可以添加 100 组壁纸。');return;}
        const i=chosen.length;
        const used=new Set(chosen.map(r=>r.at));
        const at=Array.from({length:144},(_,n)=>((7+i*3)*6+n)%144).map(n=>String(Math.floor(n/6)).padStart(2,'0')+':'+String(n%6*10).padStart(2,'0')).find(t=>!used.has(t));
        chosen.push({at,first:pick(source,i),second:pick(regular,i+1)});
      }
      if(act==='all'){
        const ids=new Set(chosen.map(r=>r.first));
        const fresh=currentList.filter(p=>!ids.has(p.id));
        if(chosen.length+fresh.length>100){setNote('超过 100 组，请先缩小筛选范围。');return;}
        fresh.forEach(p=>chosen.push({at:'',first:p.id,second:pick(regular,chosen.length+1)}));
      }
      rows();
      if(act==='add'||act==='all')list.scrollTop=list.scrollHeight;
    };
    dialog.oncancel=e=>{if(saving)e.preventDefault();};
    dialog.onclose=()=>dialog.remove();
    renderPlan();
    document.body.append(dialog);
    dialog.showModal();
  }
  async function previewFeatured() {
    if (busy || (modal && modal.open)) return;
    const base = document.querySelector('#root > :first-child');
    try {
      if (!(await refresh()) || (base && !base.isConnected) || document.querySelector('dialog[open]')) return;
      const feature = data.items.find(p => p.name === '极光海岸' && !p.custom);
      if (feature) showPreview(feature, [feature]);
      else go('gallery');
    } catch (err) { toast(err.message); }
  }
  window.gallery = {render, previewFeatured};
})();
