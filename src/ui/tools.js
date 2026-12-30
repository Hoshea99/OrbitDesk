'use strict';
function renderTimer(){
 if(page!=='home')return;
 const tm=state.timer;
 const running=!!tm.end, touched=running||tm.left!==tm.minutes*60;
 const duration=[25,45,60];
 $('.timer').innerHTML=`<div class="ring"><svg viewBox="0 0 72 72"><circle cx="36" cy="36" r="32" fill="none" stroke="#2c333c" stroke-width="4"/><circle id="arc" cx="36" cy="36" r="32" stroke="currentColor" stroke-width="4" fill="none" stroke-dasharray="201.06" stroke-linecap="round"/></svg>${icon("timer",29)}</div>
 <div><div class="focus-title">专注计时</div><div class="focus-meta">今日专注 <span id="minutes">${state.focusDay===ymd()?state.focusTotal:0}</span> 分钟</div></div><div class="spacer"></div>
 <div class="intervals" title="选择专注时长">${duration.map(m=>`<button class="${tm.minutes===m?'on':''}" data-min="${m}">${m} 分</button>`).join('')}<button data-min="custom" title="自定义时长" class="${!duration.includes(tm.minutes)?'on':''}">${icon('sliders-horizontal',15)}</button></div>
 <div class="countdown"></div><button class="btn primary" id="timerStart">${icon(running?'pause':'play',15)} ${running?'暂停':touched?'继续':'开始专注'}</button>${ib('resetTimer','rotate-ccw','重置计时')}`;
 $('#timerStart').onclick=()=>{
  if(tm.end){tm.left=Math.max(1,Math.ceil((tm.end-Date.now())/1000));tm.end=0}
  else tm.end=Date.now()+tm.left*1000;
  syncFocus();save();renderTimer();
 };
 const reset=m=>{
  function apply(){tm.minutes=m;tm.end=0;tm.left=m*60;syncFocus();save();renderTimer()}
  if(touched)confirmAction('重置专注计时','本轮尚未完成，重置后将从 '+m+' 分钟重新开始。','重置',apply,false);else apply();
 };
 $('#resetTimer').onclick=()=>reset(tm.minutes);
 $$('.intervals button').forEach(b=>b.onclick=()=>{
  if(b.dataset.min!=='custom'){if(+b.dataset.min!==tm.minutes)reset(+b.dataset.min);return}
  const d=modal('自定义专注时长',`<label for="num">分钟数 · 1 至 120</label><input id="num" class="field" type="number" min="1" max="120" required value="${tm.minutes}"><div class="foot"><button data-close class="btn">取消</button><button class="btn primary" id="setMinutes">确定</button></div>`);
  const input=d.querySelector('input');input.select();
  d.querySelector('#setMinutes').onclick=()=>{if(input.reportValidity()){d.close();reset(+input.value)}};
  input.onkeydown=e=>{if(e.key==='Enter')d.querySelector('#setMinutes').click()};
 });
 focusOptions();timerTick();
}
function timerTick(){
 const t=state.timer;
 let left=t.end?Math.ceil((t.end-Date.now())/1000):t.left;
 if(left<=0){
  const day=ymd(new Date(t.end||Date.now()));
  state.focusTotal=(state.focusDay===day?state.focusTotal:0)+t.minutes;state.focusDay=day;
  const history=state.focusHistory||(state.focusHistory={});
  history[day]=state.focusTotal;
  Object.keys(history).sort().slice(0,-365).forEach(k=>delete history[k]);
  syncFocus();
  t.end=0;t.left=t.minutes*60;
  const text='完成 '+t.minutes+' 分钟专注，起来活动一下吧。';
  toast(text);rpc('notify',{title:'专注结束',text,page:'home'});save();renderTimer();return;
 }
 if(page!=='home')return;
 const label=pad(Math.floor(left/60))+':'+pad(left%60);
 if($('.countdown').textContent===label)return;
 $('.countdown').textContent=label;
 $('#arc').style.strokeDashoffset=201.06*(1-Math.min(1,left/(t.minutes*60)));
}
let lastPulse=0;
function pulse(){
 const now=new Date(),key=ymd(now);
 if(page==='home'){
  const clock=pad(now.getHours())+':'+pad(now.getMinutes());
  if($('.time').textContent!==clock){
   $('.time').textContent=clock;
   $('.date').innerHTML=`${now.getFullYear()}年${now.getMonth()+1}月${now.getDate()}日 <i></i> 星期${'日一二三四五六'[now.getDay()]}`;
   $('#minutes').textContent=state.focusDay===key?state.focusTotal:0;updateTasks();
  }
 }
 timerTick();
 if(now-lastPulse<2500)return;
 lastPulse=+now;
 const pending=state.tasks.filter(t=>!t.done&&t.remind&&t.due?.length>10&&t.notified!==t.due&&Date.parse(t.due)<=now);
 if(pending.length){
  pending.forEach(t=>t.notified=t.due);
  const title=pending.length>1?pending.length+' 项待办已到期':'待办提醒',text=pending.map(t=>t.title).join('、').slice(0,125);
  save();rpc('notify',{title,text,page:'tasks'});toast(title+' · '+text,'查看',()=>go('tasks'));
 }
}
async function prefs(){
 const closeLabel=state.tray?'收起管理器，桌面组件继续运行':'退出 OrbitDesk';
 const closeButton=$('[data-action="close"]');
 if(closeButton){closeButton.title=closeLabel;closeButton.setAttribute('aria-label',closeLabel)}
 const registered=await rpc('prefs',{tray:state.tray,hotkey:state.hotkey});
 if(state.hotkey&&!registered){toast('Ctrl + Alt + N 已被其他程序占用');state.hotkey=false;save()}
}
function settingsPage(){
 const toggle=(k,checked)=>`<button class="switch ${checked?'on':''}" role="switch" aria-checked="${checked}" data-switch="${k}"></button>`;
 const row=(i,t,d,actions)=>`<div class="pref">${icon(i,20)}<div><strong>${t}</strong><small>${d}</small></div><div class="spacer"></div>${actions}</div>`;
 root.innerHTML=`<div class="scroll"><div class="page-h"><h1>设置</h1><div class="spacer"></div>
 <button class="btn" data-action="quit" title="保存工作记录并关闭全部桌面组件">${icon('log-out',16)} 退出 OrbitDesk</button></div>
 <h3 class="block-title">启动与后台</h3><div class="panel">
 ${row('power','登录 Windows 时启动','自动显示桌面组件和分组。移动 EXE 后请重新开启。',toggle('startup',context.startup))}
 ${row('panel-bottom','关闭窗口时保留在系统托盘',state.tray?'点 × 收起管理器。右键桌面组件标题栏可完全退出。':'点 × 保存并退出，分组框和提醒会暂时停用。',toggle('tray',state.tray))}
 ${row('orbit','系统托盘图标','在 Windows 的「其他系统托盘图标」中选择是否显示 OrbitDesk。','<button class="btn" id="traySettings">任务栏设置</button>')}
 ${row('keyboard','全局快速添加待办','在其他应用中按 Ctrl + Alt + N 唤起待办编辑器。',toggle('hotkey',state.hotkey))}
 </div><h3 class="block-title">本地数据</h3><div class="panel">
 ${row('folder','数据目录',esc(context.folder),'<button class="btn" id="openFolder">打开文件夹</button>')}
 ${row('database','迁移工作记录','导出待办、备忘录和随手记为 JSON。导入时保留现有记录。','<button class="btn" id="import">导入</button><button class="btn" id="export">导出</button>')}
 </div><h3 class="block-title">关于</h3><div class="panel">
 ${row('orbit','OrbitDesk · 3.0.2','本地桌面工具箱 · Windows x64','<button class="btn" id="license">第三方许可</button><button class="btn" data-action="keys">快捷键</button>')}
 </div></div>`;
 $$('[data-switch]').forEach(b=>b.onclick=async()=>{
  const k=b.dataset.switch;b.disabled=true;
  try{
   if(k==='startup')context.startup=await rpc('startup',{enabled:!context.startup});
   else{state[k]=!state[k];await prefs();save()}
   if(page==='settings')settingsPage();
  }finally{b.disabled=false}
 });
 $('#openFolder').onclick=()=>rpc('openFolder');
 $('#traySettings').onclick=()=>rpc('taskbarSettings');
 $('#license').onclick=async()=>modal('第三方许可','<pre>'+esc(await rpc('licenses'))+'</pre>');
 $('#export').onclick=async()=>{
  const {tasks,notes,scratch}=state;
  if(await rpc('export',{json:JSON.stringify({app:'OrbitDesk',version:1,tasks,notes,scratch},null,2)}))toast('已导出工作记录');
 };
 $('#import').onclick=async()=>{
  const text=await rpc('import');if(!text)return;
  let data;try{data=JSON.parse(text);if(data.app!=='OrbitDesk'||data.version!==1||!Array.isArray(data.tasks)||!Array.isArray(data.notes))throw Error()}
  catch{return toast('请选择由 OrbitDesk 导出的 JSON 文件')}
  const validId=i=>typeof i==='string'&&/^[a-zA-Z0-9_-]{1,100}$/.test(i);
  const seen=new Set([...state.notes,...state.tasks].map(item=>item.id));
  const unique=x=>{if(!validId(x?.id)||seen.has(x.id))return false;seen.add(x.id);return true};
  const str=v=>typeof v==='string'?v:'';
  const time=v=>Number.isFinite(v)&&v>0&&v<8640000000000000?v:Date.now();
  const tasks=data.tasks.filter(unique).filter(t=>str(t.title)).map(t=>({
   id:t.id,title:t.title,detail:str(t.detail),project:str(t.project),priority:[1,2,3].includes(t.priority)?t.priority:0,
   due:/^\d{4}-\d\d-\d\d(T\d\d:\d\d)?$/.test(str(t.due))&&Number.isFinite(Date.parse(t.due))?t.due:'',
   remind:!!t.remind,notified:str(t.notified),updated:time(t.updated),repeat:['weekday','weekly','monthly','daily'].includes(t.repeat)?t.repeat:'',
   done:!!t.done,completedAt:t.done?time(t.completedAt):0,nextId:validId(t.nextId)?t.nextId:'',
   monthDay:Number.isInteger(t.monthDay)&&t.monthDay>=1&&t.monthDay<=31?t.monthDay:0,
   previousCompletion:Number.isFinite(t.previousCompletion)?t.previousCompletion:0,
   subtasks:Array.isArray(t.subtasks)?t.subtasks.filter(s=>s&&str(s.title)).map(s=>({title:s.title,done:!!s.done})):[]
  }));
  const notes=data.notes.filter(unique).map(n=>({id:n.id,title:str(n.title),body:str(n.body),pinned:!!n.pinned,updated:time(n.updated)}));
  const scratch=str(data.scratch);
  const extra=scratch&&scratch!==state.scratch&&!state.notes.some(n=>n.body===scratch);
  if(!tasks.length&&!notes.length&&!extra)return toast('没有需要合并的新记录');
  confirmAction('合并工作记录',`新增 ${tasks.length} 项待办、${notes.length} 篇备忘录。相同 ID 的记录会跳过。${extra?'导入的随手记会另存为备忘录。':''}`,'合并',async()=>{
   if(extra)notes.push({id:crypto.randomUUID(),title:'导入的随手记',body:scratch,pinned:false,updated:Date.now()});
   const merged={...state,tasks:state.tasks.concat(tasks),notes:state.notes.concat(notes)};
   const json=JSON.stringify(merged);if(json.length>25000000)return toast('合并后工作区超过 25 MB，已取消');
   clearTimeout(saveQueue);await rpc('save',{json});state=merged;updateTasks();toast('工作记录已合并');
  },false);
 };
}
async function start(){
 context=await rpc('load');
 state={tasks:[],notes:[],tray:true,hotkey:false,scratch:'',focusTotal:0,timer:{minutes:25,left:1500,end:0},...context.state};
 shell();metrics(context.stats);await prefs();await rpc('ready',{json:JSON.stringify(state)});if(!page)go('widgets');
 syncFocus();setInterval(pulse,500);
}
start().catch(e=>{
 root.innerHTML='<h2>无法打开工作区</h2><p>'+esc(e.message)+'</p><button class="btn" id="recovery">打开数据文件夹</button> <button class="btn" id="exitFailed">退出</button>';
 $('#recovery').onclick=()=>rpc('openFolder');$('#exitFailed').onclick=()=>rpc('quit');console.error(e)
});

