'use strict';
let desktopRevision=0;
function sendSnapshot(){
 const {notes,tasks,scratch}=state;
 return rpc('widgets.snapshot',{notes,tasks,scratch,revision:desktopRevision});
}
function widgetInput({action,value,revision}){
 desktopRevision=revision;
 const scratchChanged=()=>{
  if(page==='home'){
   const box=$('#scratch');
   if(box){box.value=state.scratch;box.oninput()}
  }
 };
 switch(action){
 case 'quickToday':
  if(!planner.quickToday(value)) {
   const t={id:crypto.randomUUID(),title:value,detail:'',done:false,priority:0,due:ymd(),project:'',remind:false,repeat:'',subtasks:[],updated:Date.now()};
   state.tasks.unshift(t);updateTasks();
   if(page==='tasks')go('tasks');
  }
  break;
 case 'toggleTask':planner.toggleTask(value);break;
 case 'newDatedTask':
  if(document.querySelector('dialog[open]')){toast('请先完成当前编辑');return}
  planner.newTask(value);return;
 case 'editTask':planner.editTask(value);return;
 case 'scratch':state.scratch=value;scratchChanged();break;
 case 'noteBody':{
  const note=state.notes.find(n=>n.id===value.id);
  if(note){note.body=value.body;note.updated=Date.now();if(page==='notes')planner.editNote(note.id)}
  break;
 }
 case 'keepScratch':
  if(state.scratch.trim()){
   const n={id:crypto.randomUUID(),title:state.scratch.trim().split('\n')[0].slice(0,48),body:state.scratch,pinned:false,updated:Date.now()};
   state.notes.unshift(n);state.scratch='';scratchChanged();
   if(page==='notes')planner.editNote(n.id);
  }
  break;
 }
 if(action==='scratch'||action==='noteBody')save();else flushSave();
}
function widgetsPage(){
 root.innerHTML=`<div class="scroll wd-pane"><div class="page-h"><h1>桌面组件</h1><div class="spacer"></div>
 <button class="btn" id="resetLayout">${icon('rotate-ccw',16)} 恢复布局</button>
 <button class="btn primary" id="seeDesktop">${icon('monitor',16)} 收起管理器</button></div>
 <div class="wd-intro"><div><span>OrbitDesk &nbsp; / &nbsp; Desktop</span><h2>直接在桌面工作</h2>
 <p>收起管理器后，组件仍留在 Windows 桌面。<br>拖动标题栏移动，双击折叠，拖动右下角调整大小。</p></div></div>
 <div class="wd-sub row"><strong>独立组件</strong><span id="widgetCount" class="muted"></span><div class="spacer"></div><button id="showWidgets">全部显示</button><button id="hideWidgets">全部隐藏</button></div>
 <div class="panel" id="widgetList"></div>
 <div class="panel wd-groups"><div class="pref">${icon('panels-top-left',21)}<div><strong>桌面图标分组</strong><small>把快捷方式或文件拖入桌面框，右键标题栏可以新建其他分组。</small></div><div class="spacer"></div>
 <button class="btn" data-to="groups">管理分组 ${icon('chevron-right',14)}</button></div></div>
 <p class="wd-help">${icon('info',15)} 右键任意桌面组件或分组的标题栏，即可打开管理器或退出 OrbitDesk。</p></div>`;
 $('#resetLayout').onclick=()=>confirmAction('恢复桌面组件布局','将待办、便签、壁纸、日历和系统监控放回主屏右侧并全部显示。保留内容和图标分组。','恢复布局',()=>rpc('widgets.reset'),false);
 $('#seeDesktop').onclick=async()=>{await flushSave();rpc('widgets.hideManager')};
 $('#showWidgets').onclick=()=>rpc('widgets.all',{visible:true});
 $('#hideWidgets').onclick=()=>rpc('widgets.all',{visible:false});
 rpc('widgets.list').then(data=>{if(page==='widgets')drawWidgets(data)});
}
function drawWidgets(items){
 if(!$('#widgetList'))return;
 const info={
  tasks:['circle-check-big','在桌面添加和勾选任务，切换今天与全部。','#54dfbd'],
  notes:['sticky-note','直接输入文字，切换笔记，按 Ctrl + Enter 存为备忘录。','#c09eff'],
  gallery:['image','在桌面预览和应用壁纸，在图库设置定时轮换与分屏。','#6cb0ff'],
  calendar:['calendar-days','点日期查看当天待办，双击日期可新建待办和设置提醒。','#f6be6a'],
  monitor:['activity','在桌面查看电脑的实时资源占用。','#67d0ee']
 };
 $('#widgetCount').textContent=items.filter(it=>it.visible).length+' / '+items.length;
 $('#widgetList').innerHTML=items.map(it=>{
  const [ic,desc,color]=info[it.key];
  return `<div class="pref" data-wkey="${it.key}"><span class="wd-glyph" style="color:${color}">${icon(ic,21)}</span><div><strong>${esc(it.label)}</strong><small>${desc}</small></div>
   <div class="spacer"></div><button title="打开管理页" data-to="${it.key==='calendar'?'tasks':it.key==='monitor'?'kit':it.key}" class="ib">${icon('arrow-up-right',17)}</button>
   <button class="ib wd-fold" title="${it.collapsed?'展开':'折叠'}" ${it.visible?'':'disabled'}>${icon(it.collapsed?'chevron-down':'chevron-up',17)}</button>
   <button class="switch ${it.visible?'on':''}" role="switch" title="${it.visible?'隐藏':'显示'}${it.label}" aria-checked="${it.visible}"></button></div>`
 }).join('');
 $$('#widgetList .pref').forEach((row,i)=>{
  const it=items[i];
  row.querySelector('.wd-fold').onclick=()=>rpc('widgets.fold',{key:it.key});
  row.querySelector('.switch').onclick=()=>rpc('widgets.show',{key:it.key,visible:!it.visible});
 });
}
