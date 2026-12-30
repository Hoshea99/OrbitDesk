(function () {
  'use strict';
  const h = value => esc(String(value == null ? '' : value));
  const svg = (name, size = 16) => icon(name, size);
  const uid = () => Array.from(crypto.getRandomValues(new Uint8Array(14)), x => x.toString(16).padStart(2, '0')).join('');
  const pad = n => String(n).padStart(2, '0');
  const ymd = d => `${d.getFullYear()}-${pad(d.getMonth()+1)}-${pad(d.getDate())}`;
  function day(offset = 0, from = new Date()) {
    const d = new Date(from);
    d.setDate(d.getDate()+offset);
    return ymd(d);
  }
  function dateLabel(d) {
    if (!d) return '';
    const date = d.slice(0,10);
    return (date === day() ? '今天' : date === day(1) ? '明天' : date === day(-1) ? '昨天' :
      (date.slice(0,4) === day().slice(0,4) ? date.slice(5) : date).replaceAll('-', '/')) + (d.length > 10 ? ' ' + d.slice(11,16) : '');
  }
  const stamp = time => {
    const d = new Date(time);
    return dateLabel(ymd(d) + 'T' + pad(d.getHours())+':'+pad(d.getMinutes()));
  };
  function overdue(t) {
    return !t.done && t.due && (t.due.length === 10 ? t.due < day() : new Date(t.due).getTime() < Date.now());
  }
  const levels = ['无优先级','低优先级','中优先级','高优先级'];
  const repeats = {'':'不重复', daily:'每天', weekday:'工作日', weekly:'每周', monthly:'每月'};
  const getTask = id => state.tasks.find(t => t.id === id);
  const getNote = id => state.notes.find(n => n.id === id);
  const projects = () => [...new Set(state.tasks.map(t => t.project).filter(Boolean))].sort((a,b) => a.localeCompare(b, 'zh-CN'));
  const button = (name, label, action, style = '', text = '') =>
    `<button type="button" class="pl-btn ${style}" data-pl="${action}" title="${h(label)}" aria-label="${h(label)}">${svg(name)}${text ? `<span>${h(text)}</span>` : ''}</button>`;
  const search = (text, value) => `<label class="pl-search">${svg('search')}<input type="search" aria-label="${text}" placeholder="${text}" value="${h(value)}" title="搜索 (Ctrl+F)" autocomplete="off"></label>`;
  function changed() {
    save();
    window.dispatchEvent(new Event('plannerchange'));
  }
  let view, page, modal, refresh;
  let mode = 'active', order = 'date', project = '', query = '', draft = '';
  let noteId = '', noteQuery = '', preview = false, pinnedOnly = false;
  const folded = new Set();
  const $ = sel => view.querySelector(sel);
  function leave() {
    clearInterval(refresh);
    if (modal) modal.close();
    if (view) view.remove();
    view = null;
    page = '';
  }
  function render(next, root) {
    leave();
    page = next;
    view = document.createElement('section');
    view.className = 'pl-view pl-' + next;
    root.replaceChildren(view);
    if (page === 'tasks') {
      renderTasks();
      refresh = setInterval(() => {
        if (page === 'tasks' && !modal && !$('.pl-list').contains(document.activeElement)) taskList();
      }, 60000);
    } else renderNotes();
  }

  // A token is interpreted only when it is a separate word. Keep source code and issue numbers intact.
  function parseQuick(raw, todayOnly=false) {
    const local = page === 'tasks' && !todayOnly;
    let date='', time='', level=local && mode === 'important' ? 3 : 0, explicitLevel=false, tag='';
    const words = raw.trim().split(/\s+/);
    const title = words.filter(w => {
      if (!tag && /^#[^\d#\s][^\s#]{0,31}$/.test(w)) tag = w.slice(1);
      else if (!explicitLevel && /^![0-3]$/.test(w)) { level = +w[1]; explicitLevel=true; }
      else if (!date && ['今天','明天','后天'].includes(w)) date = day(['今天','明天','后天'].indexOf(w));
      else if (!date && /^\d{4}-\d{2}-\d{2}$/.test(w) && ymd(new Date(w+'T12:00')) === w) date = w;
      else if (!time && /^([01]?\d|2[0-3])[:：][0-5]\d$/.test(w)) time = w.replace('：',':').padStart(5,'0');
      else return true;
      return false;
    }).join(' ');
    if (!date && (todayOnly || time || (local && (mode === 'today' || mode === 'week')))) date = day();
    const due = date + (time ? 'T' + time : '');
    return { title, due, priority:level, project:tag || (local ? project : ''), remind: !!time && new Date(due).getTime() > Date.now() };
  }
  function quickToday(rawText) {
    const data = parseQuick(rawText, true);
    if (!data.title) return false;
    saveTask({...taskDefaults(), ...data}, true);
    return true;
  }
  function taskDefaults() {
    return {id:uid(), done:false, detail:'', subtasks:[], repeat:'', updated:Date.now(), ...parseQuick('')};
  }
  function renderTasks() {
    if (project && !projects().includes(project)) project='';
    view.innerHTML = `<header class="pl-head"><h1>待办清单</h1>
      ${search('搜索待办',query)}${button('plus','新建待办 (Ctrl+N)','new-task','pl-primary','新建待办')}</header>
      <div class="pl-capture"><div>${svg('plus',19)}
        <input placeholder="快速添加，试试「修复登录问题 #前端 明天 10:00 !3」" value="${h(draft)}" aria-label="快速添加待办" autocomplete="off" maxlength="240">
        ${button('corner-down-left','按 Enter 添加','quick','pl-quick-btn')}</div>
        <small></small></div>
      <div class="pl-filter"><div class="pl-tabs"></div><div class="pl-selects">
      <label title="按项目筛选">${svg('folder',15)}<select class="pl-project" aria-label="按项目筛选"></select></label>
      <label title="排序方式">${svg('arrow-down-wide-narrow',15)}<select class="pl-order" aria-label="排序方式">
      ${[['date','截止时间'],['priority','优先级'],['updated','最近更新'],['project','项目分组']].map(([k,v])=>`<option value="${k}" ${order===k?'selected':''}>${v}</option>`).join('')}</select></label></div></div>
      <div class="pl-list"></div>`;
    const box = $('.pl-capture input');
    const hint = () => {
      const t = parseQuick(draft);
      $('.pl-capture small').textContent = draft.trim() ?
        [t.project ? '#'+t.project : '', dateLabel(t.due), t.remind?'到时提醒':'', t.priority ? levels[t.priority] : ''].filter(Boolean).join('   ·   ') : '';
      $('.pl-quick-btn').disabled = !t.title;
    };
    function add() {
      const data = parseQuick(draft);
      if (!data.title) { box.focus(); return; }
      const task = {...taskDefaults(), ...data};
      draft = box.value = '';
      saveTask(task, true);
      hint();
      box.focus();
    }
    box.oninput = () => { draft=box.value; hint(); };
    box.onkeydown = e => { if (e.key === 'Enter' && !e.isComposing) { e.preventDefault(); add(); } };
    $('.pl-search input').oninput = e => { query=e.target.value; taskList(); };
    $('.pl-order').onchange = e => { order=e.target.value; folded.clear(); taskList(); };
    $('.pl-project').onchange = e => { project=e.target.value; folded.clear(); taskList(); hint(); };
    view.onclick = event => {
      const b = event.target.closest('[data-pl]');
      if (!b) return;
      const id = b.closest('[data-task]')?.dataset.task;
      switch(b.dataset.pl) {
        case 'new-task': newTask(); break;
        case 'quick': add(); break;
        case 'filter': mode=b.dataset.mode; folded.clear(); taskList(); break;
        case 'fold': {
          const key = b.dataset.group;
          if (folded.has(key)) folded.delete(key); else folded.add(key);
          taskList(); break;
        }
        case 'edit': editTask(id); break;
        case 'toggle': toggleTask(id); break;
        case 'delete': removeItem('tasks',id); break;
        case 'clear': mode='active'; query=project=''; folded.clear(); renderTasks(); break;
      }
      hint();
    };
    taskList(); hint();
  }
  function matches(t, filter) {
    if (filter === 'done') return t.done;
    if (t.done) return false;
    if (filter === 'today') return t.due && t.due.slice(0,10) === day();
    if (filter === 'week') return t.due && t.due.slice(0,10) >= day() && t.due.slice(0,10) <= day(6);
    if (filter === 'important') return t.priority === 3;
    return true;
  }
  function taskList() {
    if (page !== 'tasks') return;
    const prjs = projects();
    if (!prjs.includes(project)) project='';
    const needle = query.trim().toLowerCase();
    const results = state.tasks.filter(t => (!project || t.project === project) &&
      (!needle || [t.title,t.detail,'#'+t.project,...(t.subtasks || []).map(s=>s.title)].join(' ').toLowerCase().includes(needle)));
    $('.pl-project').innerHTML = `<option value="">全部项目</option>` + prjs.map(p=>`<option ${project===p?'selected':''} value="${h(p)}">${h(p)}</option>`).join('');
    $('.pl-tabs').innerHTML = [['active','待处理'],['today','今天'],['week','近 7 天'],['important','重要'],['done','已完成']].map(([k,v]) =>
      `<button type="button" data-pl="filter" data-mode="${k}" aria-pressed="${mode===k}">${v}<span>${results.filter(t=>matches(t,k)).length}</span></button>`).join('');
    const list = results.filter(t => matches(t, mode));
    if (!list.length) {
      const filtering = !!(project || needle || mode !== 'active');
      const label = filtering ? '查看待处理' : '新建待办';
      $('.pl-list').innerHTML = `<div class="pl-empty"><div>${svg('list-checks',31)}</div>
        <strong>${filtering ? '没有符合条件的待办' : state.tasks.length ? '待办已全部完成' : '记录你的第一条待办'}</strong>
        <p>${filtering ? '试试其他关键词，或调整筛选条件。' : '输入任务后按 Enter 添加，用 #项目 分类、!3 标记重要。'}</p>
        ${button(filtering?'list':'plus',label,filtering?'clear':'new-task','pl-soft',label)}</div>`;
      return;
    }
    const byDate = t => t.due ? t.due + (t.due.length===10?'T23:59:59':'') : 'z';
    list.sort((a,b)=>{
      if (order === 'updated') return b.updated-a.updated;
      if (order === 'priority' && a.priority!==b.priority) return b.priority-a.priority;
      if (order === 'project') {
        const cmp=(a.project||'').localeCompare(b.project||'','zh-CN');
        if (cmp) return cmp;
      }
      if (mode==='done' && order === 'date') return (b.completedAt||b.updated)-(a.completedAt||a.updated);
      return byDate(a).localeCompare(byDate(b)) || b.priority-a.priority || b.updated-a.updated;
    });
    const groups = new Map();
    for (const t of list) {
      let k = order==='priority' ? levels[t.priority] : order==='project' ? (t.project || '未分配项目') :
        order==='updated' ? '最近更新' : t.done ? '已完成' : overdue(t) ? '已逾期' :
        !t.due ? '无截止时间' : t.due.startsWith(day()) ? '今天' : t.due.startsWith(day(1)) ? '明天' : '稍后';
      if (!groups.has(k)) groups.set(k,[]);
      groups.get(k).push(t);
    }
    $('.pl-list').innerHTML=Array.from(groups, ([k,items])=>`<section class="pl-group">
      <button class="pl-group-name ${k==='已逾期'?'pl-late':''}" data-pl="fold" data-group="${h(k)}" aria-expanded="${!folded.has(k)}">
      ${svg(folded.has(k)?'chevron-right':'chevron-down',15)}${h(k)}<span>${items.length}</span></button>
      ${folded.has(k)?'':`<div class="pl-rows">${items.map(taskRow).join('')}</div>`}</section>`).join('');
  }
  function taskRow(t) {
    const subs = t.subtasks || [];
    const due = t.done && t.completedAt ? stamp(t.completedAt)+' 完成' : dateLabel(t.due);
    return `<div class="pl-row ${t.done?'pl-done':''} pl-p${t.priority|0}" data-task="${h(t.id)}">
      ${button(t.done?'circle-check':'circle',t.done?'恢复待办':'标记完成','toggle','pl-toggle')}
      <button type="button" class="pl-edit-row" data-pl="edit">
      <span class="pl-task-title" title="${h(t.title)}">${h(t.title)}</span>
      ${t.detail?svg('align-left',14):''}
      ${subs.length?`<span class="pl-small">${svg('list-checks',15)}${subs.filter(s=>s.done).length}/${subs.length}</span>`:''}
      ${t.project && order !== 'project'?`<span class="pl-tag" title="${h(t.project)}"># ${h(t.project)}</span>`:''}
      ${t.repeat?svg('repeat-2',14):''}
      ${due?`<span class="pl-small ${overdue(t)?'pl-late':''}">${svg(t.done?'check':t.remind?'bell':'calendar-days',14)}${h(due)}</span>`:''}
      ${t.priority ? `<span class="pl-flag" title="${levels[t.priority|0]}">${svg('flag',15)}</span>`:''}</button>
      ${button('trash-2','删除待办','delete','pl-trash')}</div>`;
  }
  function saveTask(t, created) {
    t.updated = Date.now();
    if (created) state.tasks.unshift(t); else Object.assign(getTask(t.id),t);
    if (page === 'tasks') {
      if (!matches(t, mode)) mode=t.done?'done':'active';
      if (project && project !== t.project) project='';
      query=$('.pl-search input').value='';
      folded.clear();
      taskList();
      if (created) $('.pl-list').querySelector(`[data-task="${CSS.escape(t.id)}"]`)?.scrollIntoView({block:'nearest'});
    }
    changed();
    if (created) toast('已添加待办','编辑',()=>editTask(t.id));
  }
  function nextDue(t) {
    if (!t.due || !t.repeat || !Object.hasOwn(repeats,t.repeat)) return '';
    const d = new Date(t.due.slice(0,10)+'T12:00');
    const original = t.monthDay || d.getDate();
    const today = day();
    if (isNaN(d.getTime()) || d.getFullYear()<1900) return '';
    do {
      if (t.repeat==='monthly') {
        d.setDate(1); d.setMonth(d.getMonth()+1);
        d.setDate(Math.min(original, new Date(d.getFullYear(),d.getMonth()+1,0).getDate()));
      } else {
        d.setDate(d.getDate() + (t.repeat==='weekly'?7:1));
        if (t.repeat==='weekday') while ([0,6].includes(d.getDay())) d.setDate(d.getDate()+1);
      }
      if (d.getFullYear()>9999) return '';
    } while (ymd(d) < today || (ymd(d)===today && t.due.length>10 && new Date(today+t.due.slice(10)).getTime()<=Date.now()));
    return ymd(d)+t.due.slice(10);
  }
  function toggleTask(id) {
    const t = getTask(id);
    if (!t) return;
    t.done = !t.done;
    t.updated = Date.now();
    t.completedAt = t.done ? t.updated : 0;
    let next = '';
    if (t.done && !t.nextId && (next=nextDue(t))) {
      t.nextId=uid();
      state.tasks.unshift({...t,id:t.nextId,nextId:'',done:false,due:next,completedAt:0,
        monthDay:t.monthDay || +t.due.slice(8,10), subtasks:(t.subtasks||[]).map(s=>({...s,done:false}))});
    } else if (!t.done && t.nextId) {
      const child=getTask(t.nextId);
      if (child && !child.done && child.updated===t.previousCompletion) {
        state.tasks.splice(state.tasks.indexOf(child),1);
        t.nextId='';
      } else if (!child) t.nextId='';
    }
    if (t.done) t.previousCompletion=t.updated;
    taskList(); changed();
    if (t.done) toast(next?'已完成，下次为 '+dateLabel(next):'已完成待办','撤销',()=>{if(getTask(id)?.done)toggleTask(id);});
  }
  function removeItem(kind,id) {
    const array=state[kind];
    const index=array.findIndex(x=>x.id===id);
    if(index<0) return;
    const item=array.splice(index,1)[0];
    if (page===kind) kind==='tasks' ? taskList() : renderNotes();
    changed();
    toast(kind==='tasks'?'已删除待办':'已删除备忘录','撤销',()=>{
      if (state[kind].some(x=>x.id===id)) return;
      state[kind].splice(index,0,item);
      if (page===kind) {
        if(kind==='tasks') taskList(); else editNote(id);
      }
      changed();
    });
  }
  function newTask() {
    const task=taskDefaults();
    if(document.querySelector('#daily')){task.due=day();task.project='';task.priority=0}
    if(typeof arguments[0]==='string' && /^\d{4}-\d{2}-\d{2}$/.test(arguments[0])){task.due=arguments[0];task.remind=false;}
    taskDialog(task,true);
  }
  function editTask(id) { const t=getTask(id); if(t) taskDialog({...t},false); }
  function taskDialog(t, created) {
    if (modal?.open) { modal.querySelector('.pl-title').focus(); return; }
    const dialog=document.createElement('dialog');
    modal=dialog;
    dialog.className='pl-modal';
    dialog.setAttribute('aria-label',created?'新建待办':'编辑待办');
    dialog.innerHTML=`<form><header><h2>${created?'新建待办':'编辑待办'}</h2>${button('x','取消 (Esc)','cancel')}</header>
      <div class="pl-fields">
        <input class="pl-title" placeholder="要完成什么？" aria-label="标题" value="${h(t.title)}" maxlength="240" required autofocus>
        <textarea class="pl-detail" aria-label="任务详情" placeholder="补充细节、链接或命令…" rows="3">${h(t.detail)}</textarea>
        <div class="pl-dueline"><span>截止时间</span><button type="button" data-pl="today">今天</button><button type="button" data-pl="tomorrow">明天</button>
        <button type="button" data-pl="clear">清除</button></div>
        <div class="pl-grid pl-duerow"><input type="date" min="1900-01-01" max="9999-12-31" aria-label="截止日期" value="${h(t.due?.slice(0,10))}">
        <input type="time" aria-label="截止时间" value="${h(t.due?.slice(11,16))}">
        <select class="pl-repeat" aria-label="重复周期" title="完成后生成下一条待办">${Object.entries(repeats).map(([k,v])=>`<option value="${k}" ${k===t.repeat?'selected':''}>${v}</option>`).join('')}</select></div>
        <label class="pl-reminder"><input type="checkbox" ${t.remind?'checked':''}>${svg('bell',14)}到时提醒<span>需设置具体时间并保持程序运行</span></label>
        <div class="pl-grid"><label>项目<input list="pl-projs" class="pl-project" placeholder="输入或选择项目" maxlength="40" value="${h(t.project)}" autocomplete="off"></label>
        <datalist id="pl-projs">${projects().map(p=>`<option value="${h(p)}"></option>`).join('')}</datalist>
        <label>优先级<select class="pl-priority">${levels.map((v,i)=>`<option value="${i}" ${i===t.priority?'selected':''}>${v}</option>`).join('')}</select></label></div>
        <div class="pl-subtitle">子任务 <span></span></div>
        <div class="pl-subs"></div>
        <div class="pl-addsub">${svg('plus')}<input placeholder="输入子任务，按 Enter 添加" aria-label="新增子任务" maxlength="240">${button('corner-down-left','添加子任务','addsub')}</div>
      </div>
      <footer>${created?'':button('trash-2','删除待办','remove','pl-danger')}<span class="pl-spacer"></span>
        ${button('x','取消','cancel','pl-cancel','取消')}<button type="submit" class="pl-btn pl-primary" title="Ctrl+Enter">${created?'创建待办':'保存更改'}<kbd>Ctrl ↵</kbd></button></footer>
      </form>`;
    document.body.appendChild(dialog);
    const q=sel=>dialog.querySelector(sel);
    const date=q('[type=date]'), time=q('[type=time]'), reminder=q('.pl-reminder input'), repeat=q('.pl-repeat'), addbox=q('.pl-addsub input');
    function dates() {
      reminder.disabled=!(date.value && time.value);
      repeat.disabled=!date.value;
      if (reminder.disabled) reminder.checked=false;
      if (repeat.disabled) repeat.value='';
    }
    date.onchange=dates;
    time.onchange=()=>{ if (time.value && !date.value) date.value=day(); dates(); };
    dates();
    function count() {
      q('.pl-subtitle span').textContent=`${dialog.querySelectorAll('.pl-sub :checked').length} / ${dialog.querySelectorAll('.pl-sub').length}`;
    }
    function sub(s) {
      const row=document.createElement('div');
      row.className='pl-sub';
      row.innerHTML=`<input aria-label="子任务状态" type="checkbox" ${s.done?'checked':''}><input aria-label="子任务" type="text" maxlength="240" value="${h(s.title)}">${button('x','移除子任务','delsub')}`;
      row.querySelector('[type=checkbox]').onchange=count;
      row.onkeydown=e=>{ if (e.key==='Enter' && !e.isComposing && !e.ctrlKey && e.target.type==='text') {e.preventDefault(); addbox.focus();} };
      q('.pl-subs').appendChild(row);
    }
    function add() {
      if (addbox.value.trim()) sub({title:addbox.value.trim(),done:false});
      addbox.value=''; addbox.focus(); count();
      addbox.scrollIntoView({block:'nearest'});
    }
    (t.subtasks || []).forEach(sub); count();
    dialog.onclick=e=>{
      const b=e.target.closest('[data-pl]');
      if(!b) return;
      switch(b.dataset.pl){
        case 'cancel': dialog.close(); break;
        case 'remove': dialog.close(); removeItem('tasks',t.id); break;
        case 'today': date.value=day(); dates(); break;
        case 'tomorrow': date.value=day(1); dates(); break;
        case 'clear': date.value=time.value=''; dates(); break;
        case 'addsub': add(); break;
        case 'delsub': b.closest('.pl-sub').remove(); count(); break;
      }
    };
    dialog.onkeydown=e=>{
      if (e.key==='Enter' && !e.isComposing) {
        if(e.ctrlKey) { e.preventDefault(); q('form').requestSubmit(); }
        else if(e.target===addbox){ e.preventDefault(); add(); }
        else if(e.target===q('.pl-title')) {e.preventDefault(); q('.pl-detail').focus();}
      }
    };
    q('form').onsubmit=e=>{
      e.preventDefault();
      const title=q('.pl-title').value.trim();
      if (!title) { q('.pl-title').focus(); return; }
      if (time.value && !date.value) date.value=day();
      const due=date.value+(time.value?'T'+time.value:'');
      const subtasks=[...dialog.querySelectorAll('.pl-sub')].map(el=>({title:el.querySelector('[type=text]').value.trim(), done:el.querySelector('[type=checkbox]').checked})).filter(s=>s.title);
      if(addbox.value.trim()) subtasks.push({title:addbox.value.trim(),done:false});
      if(due.slice(0,10)!==t.due?.slice(0,10)) t.monthDay=0;
      Object.assign(t,{title, detail:q('.pl-detail').value, project:q('.pl-project').value.trim().replace(/^#/,''),
        priority:+q('.pl-priority').value, due, remind:!!(time.value && reminder.checked), repeat:due?repeat.value:'', subtasks});
      dialog.close();
      saveTask(t,created);
    };
    dialog.onclose=()=>{ if(modal===dialog)modal=null; dialog.remove(); };
    dialog.showModal();
    q('.pl-title').focus();
  }

  // Read a small, deliberate Markdown subset. Never pass embedded HTML or link targets to the browser.
  function inline(text) {
    return text.split(/(`[^`\n]+`|\*\*[^*\n]+\*\*)/g).map((part,i)=>{
      if (!(i%2)) return h(part);
      return part.startsWith('`')?`<code>${h(part.slice(1,-1))}</code>`:`<strong>${h(part.slice(2,-2))}</strong>`;
    }).join('');
  }
  function markdown(body) {
    const lines=body.split('\n');
    const html=[];
    for (let i=0;i<lines.length;i++) {
      const line=lines[i];
      let m;
      if ((m=line.match(/^(`{3,})(.*)$/))) {
        const code=[];
        while (++i<lines.length && lines[i].trim()!==m[1]) code.push(lines[i]);
        html.push(`<div class="pl-code"><div><span>${h(m[2].trim() || '代码')}</span>${button('copy','复制代码','copy-code','','复制')}</div><pre><code>${h(code.join('\n'))}</code></pre></div>`);
      } else if ((m=line.match(/^(#{1,4})\s+(.+)$/))) {
        html.push(`<h${m[1].length}>${inline(m[2])}</h${m[1].length}>`);
      } else if ((m=line.match(/^\s*[-*] \[([ xX])\] (.*)$/))) {
        html.push(`<label><input type="checkbox" data-line="${i}" ${m[1]===' '?'':'checked'}><span>${inline(m[2])}</span></label>`);
      } else if ((m=line.match(/^\s*[-*] (.*)$/))) {
        html.push(`<div class="pl-bullet">${inline(m[1])}</div>`);
      } else if (/^---+$/.test(line)) html.push('<hr>');
      else if (line.startsWith('> ')) html.push(`<blockquote>${inline(line.slice(2))}</blockquote>`);
      else html.push(`<p>${inline(line)||'<br>'}</p>`);
    }
    return html.join('');
  }
  async function copy(text) {
    if(!text){ toast('没有可复制的内容'); return; }
    try {
      await navigator.clipboard.writeText(text);
      toast('已复制到剪贴板');
    } catch (_) {
      const input=document.createElement('textarea');
      input.value=text;
      const prev=document.activeElement;
      document.body.appendChild(input);
      input.select();
      let ok=false;
      try { ok=document.execCommand('copy'); } catch (_) {}
      input.remove(); prev?.focus();
      toast(ok?'已复制到剪贴板':'复制失败，请选中文字并按 Ctrl+C');
    }
  }
  function sortedNotes() {
    const needle=noteQuery.trim().toLowerCase();
    return state.notes.filter(n=>(!pinnedOnly || n.pinned) && (!needle || (n.title+'\n'+n.body).toLowerCase().includes(needle)))
      .sort((a,b)=>Number(!!b.pinned)-Number(!!a.pinned) || b.updated-a.updated);
  }
  function newNote() {
    const blank=state.notes.find(n=>!n.title && !n.body && !n.pinned);
    const n=blank || {id:uid(), title:'',body:'',pinned:false,updated:Date.now()};
    if(!blank) state.notes.unshift(n);
    editNote(n.id);
    if(!blank) changed();
    $('.pl-note-title')?.focus();
  }
  function editNote(id) {
    noteId=id; noteQuery=''; pinnedOnly=preview=false;
    if(page!=='notes') go('notes');
    else renderNotes();
  }
  function noteList(notes = sortedNotes()) {
    const el=$('.pl-note-list');
    const top=el.scrollTop;
    el.innerHTML=notes.length?notes.map(n=>{
      const sample=n.body.replace(/\s+/g,' ').trim().slice(0,100);
      return `<button class="pl-note-card" data-pl="pick" data-note="${h(n.id)}" aria-pressed="${n.id===noteId}">
        <b>${n.pinned?svg('pin',13):''}<span>${h(n.title.trim()||'无标题')}</span></b>
        <span>${h(sample||'暂无内容')}</span>
        <small>${h(stamp(n.updated))}</small></button>`;
    }).join(''):`<div class="pl-no-match">${state.notes.length?'没有符合条件的备忘录':'还没有备忘录'}</div>`;
    el.scrollTop=top;
    $('.pl-note-count').textContent=notes.length;
  }
  function renderNotes() {
    const notes=sortedNotes();
    if(!notes.some(n=>n.id===noteId)) {noteId=notes[0]?.id||''; preview=false;}
    view.innerHTML=`<header class="pl-head"><h1>备忘录 <span class="pl-note-count"></span></h1>
      ${button('plus','新建备忘录 (Ctrl+Shift+N)','new-note','pl-primary','新建备忘录')}</header>
      <div class="pl-notebook">
        <div class="pl-library"><div>${search('搜索标题或正文',noteQuery)}
          ${button('pin','只看置顶','filter-note',pinnedOnly?'pl-on':'')}</div>
          <div class="pl-note-list"></div>
        </div>
        <div class="pl-editor"></div>
      </div>`;
    $('.pl-search input').oninput=e=>{
      noteQuery=e.target.value;
      const results=sortedNotes();
      if (!results.some(n=>n.id===noteId)) {noteId=results[0]?.id||''; preview=false; editor();}
      noteList(results);
    };
    view.onclick=e=>{
      const b=e.target.closest('[data-pl]');
      if(!b) return;
      const n=getNote(noteId);
      switch(b.dataset.pl){
        case 'new-note': newNote(); break;
        case 'pick': noteId=b.dataset.note; preview=false; noteList(); editor(); break;
        case 'filter-note': pinnedOnly=!pinnedOnly; renderNotes(); break;
        case 'reset': pinnedOnly=false; noteQuery=''; renderNotes(); break;
        case 'pin': n.pinned=!n.pinned; n.updated=Date.now(); if(!n.pinned)pinnedOnly=false; renderNotes(); changed(); break;
        case 'preview': switchPreview(); break;
        case 'copy': copy(n.body||n.title); break;
        case 'copy-code': copy(b.closest('.pl-code').querySelector('pre').textContent); break;
        case 'task': taskDialog({...taskDefaults(),title:(n.title||n.body.split('\n')[0]).slice(0,240),detail:n.body},true); break;
        case 'delete-note': removeItem('notes',noteId); break;
        case 'bold': format('**','**'); break;
        case 'heading': format('## ','',true); break;
        case 'check': format('- [ ] ','',true); break;
        case 'code': format('```\n','\n```',true); break;
      }
    };
    noteList(notes); editor();
    $('.pl-note-card[aria-pressed=true]')?.scrollIntoView({block:'nearest'});
  }
  function editor() {
    const el=$('.pl-editor');
    const n=getNote(noteId);
    if(!n){
      const empty=!state.notes.length;
      el.innerHTML=`<div class="pl-empty"><div>${svg('notebook-pen',29)}</div>
        <strong>${empty?'随手记下灵感、命令与代码':'没有符合条件的备忘录'}</strong>
        <p>${empty?'支持 Markdown 预览、代码复制和清单勾选。':'请调整搜索条件或取消置顶筛选。'}</p>
        ${empty?button('plus','新建备忘录','new-note','pl-soft','新建备忘录'):button('list','查看全部','reset','pl-soft','查看全部')}</div>`;
      return;
    }
    el.innerHTML=`<div class="pl-note-tools">
      ${button('pin',n.pinned?'取消置顶':'置顶','pin',n.pinned?'pl-on':'')}
      ${button('copy','复制正文','copy')}
      ${button('list-plus','从备忘录创建待办','task')}
      ${button('trash-2','删除备忘录','delete-note','pl-danger')}
      <span class="pl-spacer"></span>
      ${button(preview?'pencil':'eye','编辑 / 预览 (Ctrl+E)','preview',preview?'pl-on':'',preview?'编辑':'预览')}</div>
      <input class="pl-note-title" type="text" aria-label="备忘录标题" maxlength="220" placeholder="无标题" value="${h(n.title)}" ${preview?'readonly':''}>
      <div class="pl-markdown" ${preview?'':'hidden'}>${preview?markdown(n.body):''}</div>
      <div class="pl-format" ${preview?'hidden':''}>
        ${button('heading-2','二级标题','heading')}${button('bold','粗体 (Ctrl+B)','bold')}${button('list-checks','清单','check')}${button('code-xml','代码块','code')}
        <span class="pl-spacer"></span><span>Markdown</span></div>
      <textarea class="pl-note-body" ${preview?'hidden':''} aria-label="备忘录正文" spellcheck="false" placeholder="写下想法，或粘贴一段代码…&#10;&#10;Ctrl+E 预览 Markdown"></textarea>
      <footer><span></span><span>自动保存</span></footer>`;
    const status=()=>{
      $('.pl-editor footer span').textContent=`${stamp(n.updated)}  ·  ${Array.from(n.body).length} 字符`;
    };
    const update=()=>{
      n.updated=Date.now();
      if(noteQuery && !sortedNotes().some(x=>x.id===n.id)) noteQuery=$('.pl-search input').value='';
      noteList(); status(); changed();
    };
    status();
    const title=$('.pl-note-title'), body=$('.pl-note-body');
    $('.pl-markdown').onchange=e=>{
      const line=e.target.dataset.line;
      if(line===undefined) return;
      const lines=n.body.split('\n');
      lines[line]=lines[line].replace(/\[[ xX]\]/,e.target.checked?'[x]':'[ ]');
      n.body=body.value=lines.join('\n'); update();
    };
    body.value=n.body;
    title.oninput=()=>{ n.title=title.value; update(); };
    title.onkeydown=e=>{ if(e.key==='Enter'&&!e.isComposing){e.preventDefault();body.focus();} };
    body.oninput=()=>{ n.body=body.value; update(); };
    body.onkeydown=e=>{
      if(e.isComposing) return;
      if(e.key==='Tab' && !e.shiftKey){ e.preventDefault(); insert(body,'    '); }
      if(e.key.toLowerCase()==='b' && e.ctrlKey){ e.preventDefault(); format('**','**'); }
    };
  }
  function insert(body, value) {
    body.focus();
    // Chromium's editing command records insertions on the same undo stack as typing.
    if(!document.execCommand('insertText',false,value)){
      body.setRangeText(value,body.selectionStart,body.selectionEnd,'end');
      body.dispatchEvent(new Event('input'));
    }
  }
  function format(prefix,suffix,ownLine=false) {
    const body=$('.pl-note-body');
    if(!body)return;
    const start=body.selectionStart;
    const selected=body.value.slice(start,body.selectionEnd);
    if(ownLine && start>0 && body.value[start-1]!=='\n')prefix='\n'+prefix;
    if(suffix.endsWith('```') && body.selectionEnd<body.value.length && body.value[body.selectionEnd]!=='\n')suffix+='\n';
    insert(body,prefix+selected+suffix);
    body.setSelectionRange(start+prefix.length,start+prefix.length+selected.length);
  }
  function switchPreview() {
    const note=getNote(noteId);
    if(!note) return;
    const body=$('.pl-note-body'), panel=$('.pl-markdown');
    preview=!preview;
    $('.pl-note-title').readOnly=preview;
    $('.pl-format').hidden=body.hidden=preview;
    panel.hidden=!preview;
    $('[data-pl="preview"]').outerHTML=button(preview?'pencil':'eye','编辑 / 预览 (Ctrl+E)','preview',preview?'pl-on':'',preview?'编辑':'预览');
    if(preview) panel.innerHTML=markdown(note.body);
    else body.focus();
  }
  document.addEventListener('keydown', e=>{
    if(!view || e.isComposing || e.defaultPrevented || document.querySelector('dialog[open]') || !e.ctrlKey || e.shiftKey || e.altKey) return;
    if(e.key.toLowerCase()==='f') {
      e.preventDefault();
      $('.pl-search input').focus();
      $('.pl-search input').select();
    }
    if(page==='notes' && e.key.toLowerCase()==='e') { e.preventDefault(); switchPreview(); }
  });
  window.planner={render,leave,newTask,editTask,toggleTask,newNote,editNote,quickToday};
})();
