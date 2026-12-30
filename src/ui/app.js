'use strict';
const $=s=>document.querySelector(s), $$=s=>Array.from(document.querySelectorAll(s)), root=$('#root');
let state={}, page='', context, idSeq=0, todayKey='', saveQueue, pendingDraft='', stamp=0;
const inflight=new Map(), bridge=window.chrome.webview;
const pad=n=>String(n).padStart(2,'0'), ymd=(d=new Date())=>[d.getFullYear(),pad(d.getMonth()+1),pad(d.getDate())].join('-');
function esc(v){return String(v??'').replace(/[&<>'"]/g,x=>({'&':'&amp;','<':'&lt;','>':'&gt;',"'":'&#39;','"':'&quot;'})[x]);}
const svgCache={};
function icon(name,size=18){
 const key=name+size;
 if(!svgCache[key]){
  const n=name.replace(/(^|-)(.)/g,(_,p,c)=>c.toUpperCase());
  const data=lucide.icons[n]||lucide.icons.Circle;
  svgCache[key]=`<svg width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-linecap="round" stroke-linejoin="round" stroke-width="1.8" aria-hidden="true">${data.map(([tag,attrs])=>'<'+tag+' '+Object.entries(attrs).map(([k,v])=>k+'="'+esc(v)+'"').join(' ')+'/>').join('')}</svg>`;
 }
 return svgCache[key];
}
function toast(message,label,cb){
 const el=document.createElement('div');el.className='msg';el.textContent=message;
 if(label&&cb){const btn=document.createElement('button');btn.textContent=label;btn.onclick=()=>{el.remove();cb()};el.append(btn)}
 const box=$('#toasts');if(box.childElementCount>2)box.firstChild.remove();box.append(el);
 setTimeout(()=>el.remove(),cb?6000:3200);
}
function rpc(cmd,args={}){
 return new Promise((res,rej)=>{const rid=++idSeq;inflight.set(rid,{res,rej});bridge.postMessage({rid,cmd,args});});
}
window.addEventListener('unhandledrejection',e=>toast(e.reason?.message||'操作失败'));
function save(){
 clearTimeout(saveQueue);
 saveQueue=setTimeout(flushSave,180);
}
function flushSave(){clearTimeout(saveQueue);saveQueue=0;return rpc('save',{json:JSON.stringify(state),revision:desktopRevision}).catch(e=>{toast('保存失败 · '+e.message);throw e})}
function navigate(action){
 if(document.querySelector('dialog[open]'))return;
 if(action==='newTask')planner.newTask();
 else if(action==='newNote')planner.newNote();
 else go(action);
}
bridge.addEventListener('message',ev=>{
 const {kind,data,error,rid}=ev.data;
 if(rid){const req=inflight.get(rid);if(req){inflight.delete(rid);error?req.rej(Error(error)):req.res(data)}return}
 switch(kind){
 case 'maximize':maximize(data);break;
 case 'metrics':metrics(data);break;
 case 'pulse':pulse();break;
 case 'groups':if(page==='groups')loadGroups();break;
 case 'navigate':navigate(data);break;
 case 'widgetInput':widgetInput(data);break;
 case 'widgetLayout':if(page==='widgets')drawWidgets(data);break;
 case 'widgetRefresh':sendSnapshot();break;
 case 'flushWidget':if(saveQueue)flushSave();break;
 case 'exitRequested':{
  const reply=saved=>bridge.postMessage({cmd:'exitSaved',rid:0,args:{sequence:data,saved}});
  flushSave().then(()=>reply(true),()=>reply(false));break;
 }
 case 'galleryChanged':if(page==='gallery')gallery.render(root);break;
 case 'quiet':if(page==='kit')quietLabel(data);break;
 case 'kitRefresh':if(page==='kit')kitPage();break;
 }
});
function maximize(on){$('#maximize').innerHTML=icon(on?'copy':'square',on?14:13);$('#maximize').title=on?'还原':'最大化'}
function modal(name,html,cls=''){
 const el=document.createElement('dialog');el.className='od-modal '+cls;
 el.innerHTML=`<div class="row modal-head"><h2>${esc(name)}</h2><div class="spacer"></div><button class="ib" title="关闭" data-close>${icon('x')}</button></div>`+html;
 document.body.append(el);el.addEventListener('click',e=>{if(e.target.closest('[data-close]'))el.close()});
 el.addEventListener('close',()=>el.remove());el.showModal();return el;
}
function confirmAction(title,body,label,fn,danger=true){
 const el=modal(title,`<p>${esc(body)}</p><div class="foot"><button class="btn" data-close>取消</button><button class="btn ${danger?'danger':'primary'}" id="yes">${esc(label)}</button></div>`);
 el.querySelector('#yes').onclick=()=>{el.close();fn()};
}
const pages={home:['layout-dashboard','工作台'],tasks:['circle-check-big','待办清单'],notes:['notebook-pen','备忘录'],gallery:['image','壁纸图库'],groups:['panels-top-left','图标分组'],dev:['square-terminal','开发工具'],widgets:['panels-right-bottom','桌面组件'],kit:['blocks','效率工具'],settings:['settings','设置']};
function go(key,showRotation=false){
 if(!pages[key])return;
 planner.leave();page=key;
 $$('.nav').forEach(b=>b.classList.toggle('on',b.dataset.to===key));
 root.replaceChildren();root.scrollTop=0;
 if(key==='home')home();
 else if(key==='notes'||key==='tasks')planner.render(key,root);
 else if(key==='gallery')gallery.render(root,showRotation);
 else if(key==='groups')groupsPage();
 else if(key==='dev')developerTools();
 else if(key==='widgets')widgetsPage();
 else if(key==='kit')kitPage();
 else if(key==='settings')settingsPage();
}
function shell(){
 const nav=key=>`<button class="nav" data-to="${key}" title="${pages[key][1]}">${icon(pages[key][0],19)}<span>${pages[key][1]}</span>${key==='tasks'?'<span class="count"></span>':''}</button>`;
 $('#nav').innerHTML='<div class="navtitle">桌面</div>'+['widgets','groups','gallery','kit'].map(nav).join('')+'<div class="navtitle">工作空间</div>'+['home','tasks','notes','dev'].map(nav).join('');
 $('#extraNav').innerHTML=nav('settings');
 document.body.classList.toggle('compact',!!state.compact);
 $$('[data-icon]').forEach(e=>e.innerHTML=icon(e.dataset.icon,e.closest('.win')?16:18));
 maximize(context.maximized);
 document.addEventListener('click',async e=>{
  const to=e.target.closest('[data-to]')?.dataset.to;if(to)return go(to);
  const act=e.target.closest('[data-action]')?.dataset.action;
  if(act==='search')commandMenu();
  if(act==='keys')keyboardHelp();
  if(act==='collapse'){state.compact=document.body.classList.toggle('compact');save()}
  if(act==='max'||act==='min')rpc(act);
  if(act==='close'||act==='quit'){await flushSave();bridge.postMessage({cmd:act,args:{},rid:0})}
 });
 document.addEventListener('keydown',e=>{
  if(e.isComposing||document.querySelector('dialog[open]'))return;
  const k=e.key.toLowerCase();
  if(e.ctrlKey&&!e.altKey&&['n','k',',','1','2','3','4','5','6','7','8'].includes(k)){
   e.preventDefault();
   if(k==='n')e.shiftKey?planner.newNote():planner.newTask();
   else if(k==='k')commandMenu();else go(k===','?'settings':['widgets','groups','gallery','home','tasks','notes','dev','kit'][+k-1]);
  }else if(k==='f1'){e.preventDefault();keyboardHelp()}
 });
 window.addEventListener('plannerchange',updateTasks);
 window.addEventListener('blur',()=>{if(saveQueue)flushSave()});
}
const historyStats={cpu:[],memory:[]};
function metrics(data){
 $('#system').innerHTML=['cpu','memory'].map((k,i)=>{
  const a=historyStats[k];a.push(data[k]);if(a.length>28)a.shift();
  const points=a.map((v,j)=>`${(28-a.length+j)*3},${22-v*.2}`).join(' '), color=i?'#b49bfa':'#4dd1b0';
  return `<div class="meter" title="${i?'物理内存 '+data.ram+' GB':'处理器占用率'}"><span>${i?'内存':'CPU'}</span><svg width="64" height="26" viewBox="0 0 81 26" preserveAspectRatio="none"><line x1="0" y1="22" x2="81" y2="22" stroke="#2d323e"/><polyline points="${points}" stroke="${color}" stroke-width="1.5" fill="none"/><circle cx="80" cy="${22-data[k]*.2}" r="1.6" fill="${color}"/></svg><b>${data[k]}%</b></div>`;
 }).join('');
}
function ib(id,ic,label){return `<button id="${id}" title="${label}" aria-label="${label}" class="ib">${icon(ic,17)}</button>`}
function home(){
 root.innerHTML=`<div class="dash">
  <div class="hero"><div><div class="time"></div><div class="date"></div></div>
  <button class="hero-link" title="预览并设置此壁纸">${icon('image',15)} 极光海岸 ${icon('chevron-right',14)}</button></div>
  <div class="dash-columns"><div class="panel">
  <div class="d-head">${icon('circle-check-big',20)}<strong>今日待办</strong><span class="d-count"></span><div class="spacer"></div>${ib('newTask','plus','新建详细待办 · Ctrl+N')}${ib('allTasks','arrow-up-right','查看全部待办')}</div>
  <div class="quick">${icon('plus',17)}<input id="capture" maxlength="240" placeholder="添加任务，回车保存" title="支持 #项目、明天、10:00、!3 优先级" value="${esc(pendingDraft)}">${ib('addToday','corner-down-left','添加到今天')}</div>
  <div id="daily"></div></div>
  <div class="panel scratch"><div class="d-head">${icon('square-pen',20)}<strong>随手记</strong><div class="spacer"></div><small id="saved">自动保存</small>${ib('allNotes','arrow-up-right','打开备忘录')}</div>
  <textarea id="scratch" spellcheck="false" maxlength="120000" placeholder="记下灵感、命令或代码片段…"></textarea>
  <div class="s-foot"><span id="length"></span><div class="spacer"></div>${ib('copyScratch','copy','复制内容')}${ib('erase','trash-2','清空随手记')}<button id="keep">存为备忘录 ${icon('arrow-right',14)}</button></div>
  </div></div>
  <div class="panel timer"></div></div>`;
 $('.hero-link').onclick=()=>gallery.previewFeatured();
 $('#newTask').onclick=()=>planner.newTask();$('#allTasks').onclick=()=>go('tasks');$('#allNotes').onclick=()=>go('notes');
 const add=()=>{const box=$('#capture');if(planner.quickToday(box.value)){pendingDraft=box.value=''}box.focus()};
 $('#capture').oninput=e=>pendingDraft=e.target.value;
 $('#capture').onkeydown=e=>{if(e.key==='Enter'&&!e.isComposing)add()};$('#addToday').onclick=add;
 const scratch=$('#scratch');scratch.value=state.scratch;
 function length(){$('#length').textContent=scratch.value.length+' 字';$('#keep').disabled=!scratch.value.trim();$('#erase').disabled=$('#copyScratch').disabled=!scratch.value}
 length();
 scratch.oninput=()=>{state.scratch=scratch.value;length();save()};
 scratch.onkeydown=e=>{if(e.key==='Tab'&&!e.shiftKey){e.preventDefault();scratch.setRangeText('    ',scratch.selectionStart,scratch.selectionEnd,'end');scratch.oninput()}};
 $('#copyScratch').onclick=()=>copyText(scratch.value);
 $('#erase').onclick=()=>{
  const prev=scratch.value;scratch.value='';scratch.oninput();
  toast('随手记已清空','撤销',()=>{state.scratch=prev+(state.scratch?'\n'+state.scratch:'');if(page==='home'){scratch.value=state.scratch;length()}save()});
 };
 $('#keep').onclick=()=>{
  const body=scratch.value,n={id:crypto.randomUUID(),title:body.trim().split('\n')[0].slice(0,48),body,pinned:false,updated:Date.now()};
  state.notes.unshift(n);state.scratch='';save();planner.editNote(n.id);toast('已存为备忘录');
 };
 updateTasks();renderTimer();pulse();
}
async function copyText(text){
 try{await navigator.clipboard.writeText(text);toast('已复制到剪贴板')}catch{toast('请选中内容后按 Ctrl+C 复制')}
}
function updateTasks(){
 const count=state.tasks.filter(t=>!t.done).length;$('.nav .count').textContent=count||'';
 if(page!=='home')return;
 const key=ymd();
 const tasks=state.tasks.filter(t=>t.due?.slice(0,10)===key||(!t.done&&t.due&&t.due.slice(0,10)<key)).sort((a,b)=>+a.done- +b.done||b.priority-a.priority||a.due.localeCompare(b.due));
 $('.d-count').textContent=tasks.filter(t=>t.done).length+' / '+tasks.length;
 const list=$('#daily');
 list.innerHTML=tasks.length?tasks.map(t=>{
  const overdue=t.due.slice(0,10)<key,when=overdue?t.due.slice(5,10).replace('-','/'):(t.due.slice(11,16)||'');
  return `<div class="daily-task ${t.done?'isDone':''}"><button class="box" title="${t.done?'取消完成':'完成'}" style="color:${t.done?'var(--accent)':['#8793a4','#6caafa','#f1ba6a','#fb8385'][t.priority]}">${icon(t.done?'circle-check':'circle',18)}</button><button class="title" title="${esc(t.title)}">${esc(t.title)}</button>${t.project?'<small class="tag ellip">'+esc(t.project)+'</small>':''}<small class="${!t.done&&(overdue||new Date(t.due)<Date.now()&&t.due.length>10)?'late':''}">${when}</small></div>`;
 }).join(''):`<div class="d-empty">
 <svg width="86" height="62" viewBox="0 0 86 62" fill="none"><rect x="18" y="9" width="37" height="43" rx="6" transform="rotate(-14 36 30)" fill="#222c32" stroke="#3a4a51"/><rect x="26" y="5" width="37" height="46" rx="6" transform="rotate(7 44 27)" fill="#1f292e" stroke="#52706e"/>
 <path d="M35 16l16 2M34 23l19 2M33 30l11 1" stroke="#618783" stroke-width="2" stroke-linecap="round"/><circle cx="57" cy="42" r="13" fill="#1c443f" stroke="#45b79f"/><path d="M51 42l4 4 8-9" stroke="#72e0c2" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round"/></svg>
 今天还没有待办<small>按 Ctrl + N 添加详细任务</small></div>`;
 [...list.querySelectorAll('.daily-task')].forEach((row,i)=>{row.children[0].onclick=()=>planner.toggleTask(tasks[i].id);row.children[1].onclick=()=>planner.editTask(tasks[i].id)});
}
function keyboardHelp(){
 modal('键盘快捷键',[['搜索与命令','Ctrl + K'],['新建待办','Ctrl + N'],['新建备忘录','Ctrl + Shift + N'],['桌面组件、分组、壁纸','Ctrl + 1 ~ 3'],['工作台、待办、备忘录、开发工具','Ctrl + 4 ~ 7'],['效率工具与全局快捷键','Ctrl + 8'],['搜索当前清单或备忘录','Ctrl + F'],['Markdown 预览','Ctrl + E'],['保存待办详情','Ctrl + Enter'],['打开设置','Ctrl + ,'],['快捷键帮助','F1'],['全局新建待办（需在设置启用）','Ctrl + Alt + N']].map(([title,k])=>`<div class="keyrow">${title}<kbd>${k}</kbd></div>`).join('')+'<p>快速录入示例</p><code>排查超时 #后端 明天 10:00 !3</code><p>用空格分隔项目、日期、时间和优先级。!3 为高优先级。指定未来时间时会自动开启提醒。</p>');
}
function commandMenu(){
 const el=modal('','','palette');el.innerHTML=`<div class="row">${icon('search',21)}<input placeholder="查找待办、备忘录或执行命令…" aria-label="搜索"><kbd>Esc</kbd></div><div id="results"></div>`;
 const input=el.querySelector('input'),box=el.querySelector('#results');let selected=0;
 const actions=[['plus','新建待办','Ctrl + N',()=>planner.newTask()],['square-pen','新建备忘录','Ctrl + Shift + N',()=>planner.newNote()],
 ...Object.entries(pages).map(([k,[i,v]])=>[i,v,'打开',()=>go(k)]),
 ...kitActions.map(([k,i,v])=>[i,v,'效率工具',()=>openKit(k)]),
 ...state.tasks.map(t=>['circle-check',t.title,t.done?'已完成':'待办',()=>planner.editTask(t.id),[t.detail,t.project].join(' ')]),
 ...state.notes.map(n=>['notebook-pen',n.title||n.body.slice(0,40)||'无标题','备忘录',()=>planner.editNote(n.id),n.body])];
 function search(){
  const q=input.value.trim().toLowerCase();selected=0;
  const found=actions.filter(a=>(a[1]+' '+(a[4]||'')).toLowerCase().includes(q)).slice(0,70);
  box.innerHTML=found.map(([i,v,type],idx)=>`<button class="result ${idx===0?'selected':''}">${icon(i)}<span class="ellip">${esc(v)}</span><div class="spacer"></div><small>${type}</small></button>`).join('')||'<p style="text-align:center">没有找到相关内容</p>';
  [...box.querySelectorAll('button')].forEach((btn,i)=>btn.onclick=()=>{el.close();found[i][3]()});
 }
 input.oninput=search;search();input.focus();
 input.onkeydown=e=>{
  const rows=box.querySelectorAll('button');if(e.isComposing||!rows.length)return;
  if(e.key==='Enter'){e.preventDefault();return rows[selected].click()}
  if(['ArrowDown','ArrowUp'].includes(e.key)){e.preventDefault();rows[selected].classList.remove('selected');selected=(selected+(e.key==='ArrowDown'?1:-1)+rows.length)%rows.length;rows[selected].classList.add('selected');rows[selected].scrollIntoView({block:'nearest'})}
 };
}

