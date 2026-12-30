'use strict';
const kitActions=[
 ['launch','search','快速启动','搜索应用、文件和命令，固定常用目录。'],
 ['clipboard','clipboard-list','超级剪贴板','搜索和置顶文本或图片。历史记录需手动开启。'],
 ['shot','scan-line','截图与贴图','框选、标注、提取文字，或将图片钉在屏幕上。'],
 ['shelf','folder-input','文件中转站','从资源管理器拖入文件，在另一个窗口拖出副本。'],
 ['monitor','activity','系统监控','查看 CPU、GPU、内存、网速、温区和系统盘。'],
 ['calendar','calendar-days','桌面日历','按日期查看待办和截止日，添加带提醒的任务。'],
 ['focus','timer','专注模式','设置番茄钟、收起桌面，查看近七天专注统计。'],
 ['gallery','images','自动换壁纸','设置轮换计划，或为两块屏幕分别选图。']
];
function syncFocus(){return rpc('kit.focus',{active:!!state.hideOnFocus&&state.timer.end>Date.now()})}
function focusOptions(){
 const title=$('.focus-title');if(!title)return;
 title.innerHTML='专注计时 <button id="focusOptions" title="专注设置与统计">'+icon('chart-no-axes-column',16)+'</button>';
 $('#focusOptions').onclick=focusDetails;
}
function focusDetails(){
 const days=Array.from({length:7},(_,i)=>{const d=new Date();d.setDate(d.getDate()-6+i);const k=ymd(d);return {label:i===6?'今天':k.slice(5).replace('-','/'),value:state.focusDay===k?state.focusTotal:state.focusHistory?.[k]||0}});
 const max=Math.max(1,...days.map(d=>d.value));
 const el=modal('专注模式',`<p>近七天完成了 <b>${days.reduce((a,d)=>a+d.value,0)}</b> 分钟专注</p>
 <div class="kit-history">${days.map(d=>`<div><b>${d.value}</b><i style="height:${Math.max(2,d.value/max*82)}px"></i><span>${d.label}</span></div>`).join('')}</div>
 <div class="row"><div>专注时收起桌面图标与组件</div><div class="spacer"></div><button id="quietFocus" class="switch" role="switch" aria-label="专注时收起桌面"></button></div>
 <p>暂停、重置或结束时恢复。也可通过托盘菜单随时恢复桌面。</p><div class="foot"><button data-close class="btn primary">返回计时</button></div>`);
 const toggle=el.querySelector('#quietFocus');
 const draw=()=>{toggle.classList.toggle('on',!!state.hideOnFocus);toggle.setAttribute('aria-checked',!!state.hideOnFocus)};
 toggle.onclick=()=>{state.hideOnFocus=!state.hideOnFocus;draw();syncFocus();save()};draw();
}
function quietLabel(hidden){
 const b=$('#kitQuiet');if(b)b.innerHTML=icon(hidden?'eye':'eye-off',16)+(hidden?'恢复桌面':'收起桌面');
}
async function openKit(k){
 if(k==='gallery')return go(k,true);
 if(k==='focus'){go('home');focusDetails();return}
 if(['monitor','calendar'].includes(k)){
   await rpc('widgets.show',{key:k,visible:true});
   const info=await rpc('widgets.list');
   if(info.find(x=>x.key===k)?.collapsed)await rpc('widgets.fold',{key:k});
   toast('组件已在桌面启用','管理组件',()=>go('widgets'));if(page==='kit')kitPage();return
 }
 if(k==='shot')await flushSave();
 await rpc('kit.open',{key:k});
}
let kitSection='tools',kitStamp=0;
async function kitPage(next){
 if(next)kitSection=next;
 const stamp=++kitStamp,top=$('.kit-wrap')?.scrollTop||0;
 const [data,widgets]=await Promise.all([rpc('kit.list',{windows:kitSection==='pins'}),rpc('widgets.list')]);
 if(stamp!==kitStamp||page!=='kit'||!data)return;
 const nav=[['tools','常用工具'],['windows','双屏工作区'],['pins','窗口置顶'],['keys','全局快捷键']];
 root.innerHTML=`<div class="scroll kit-wrap">
 <div class="page-h"><h1>效率工具</h1><div class="spacer"></div><button class="btn" id="kitQuiet"></button></div>
 <div class="kit-nav">${nav.map(([k,v])=>`<button data-section="${k}" class="${kitSection===k?'active':''}">${v}</button>`).join('')}</div>
 <div id="kitPane"></div></div>`;
 quietLabel(data.hidden);
 $('#kitQuiet').onclick=()=>openKit('quiet');
 $$('.kit-nav button').forEach(b=>b.onclick=()=>kitPage(b.dataset.section));
 const pane=$('#kitPane'), shortcut=k=>data.shortcuts.find(x=>x.key===k);
 const badge=k=>{const x=shortcut(k);return x?`<kbd>${x.active?x.label:x.on?'快捷键不可用':'已关闭'}</kbd>`:''};
 const text=t=>`<p class="kit-note">${t}</p>`;
 const windows=data.windows;
 const empty=text('未发现可管理的应用窗口。请先打开普通应用窗口，再点刷新。');
 const caption=i=>`<span class="kit-screen">${icon('monitor',15)} ${i.screen}</span><div class="kit-desc"><strong class="ellip">${esc(i.title)}</strong><small>${esc(i.app)}${i.mini?' · 最小化':''}</small></div>`;
 if(kitSection==='tools'){
  pane.innerHTML=`<div class="kit-grid">${kitActions.map(([k,ic,label,desc],i)=>{
    const widget=['calendar','monitor'].includes(k)&&widgets.find(w=>w.key===k);
    return `<button class="panel kit-card" data-kit="${k}" style="--k:${['#66dcbc','#baacfa','#84bfff','#e9b67d'][i%4]}">
    <span class="kit-glyph">${icon(ic,21)}</span><b>${label}</b><span class="spacer"></span>${widget?`<small>${widget.visible?'已启用':'添加到桌面'}</small>`:badge(k)}${icon('arrow-up-right',16)}<span class="kit-summary">${desc}</span></button>`
  }).join('')}</div>
  <div class="kit-quick"><button id="showProfiles">${icon('panels-top-left',19)} 保存与恢复双屏布局</button><button id="showPins">${icon('pin',18)} 窗口置顶与透明度 ${badge('pin')}</button></div>`;
  $$('[data-kit]').forEach(b=>b.onclick=()=>openKit(b.dataset.kit));
  $('#showProfiles').onclick=()=>kitPage('windows');$('#showPins').onclick=()=>kitPage('pins');
 }else if(kitSection==='keys'){
  const labels={launch:'快速启动',clipboard:'超级剪贴板',shot:'截图与贴图',shelf:'文件中转站',pin:'当前窗口置顶或取消',double:'收起或恢复桌面图标和组件'};
  pane.innerHTML=`<div class="panel">${data.shortcuts.map(x=>`<div class="pref">${icon(x.key==='double'?'mouse':'keyboard')}<div><strong>${labels[x.key]}</strong>${x.on&&!x.active?'<small class="kit-warn">注册失败，请检查其他程序是否占用，再关闭并重新开启。</small>':''}</div><div class="spacer"></div><kbd>${x.label}</kbd><button data-bind="${x.key}" class="switch ${x.on?'on':''}" aria-label="${labels[x.key]}" role="switch" aria-checked="${x.on}"></button></div>`).join('')}</div>`+text('Alt + Space 开启时会替代 Windows 的窗口菜单。远程客户端可能把组合键转发给远端。需要时可关闭对应快捷键，从系统托盘打开工具。');
  $$('[data-bind]').forEach(b=>b.onclick=async()=>{b.disabled=true;try{await rpc('kit.toggle',{key:b.dataset.bind});await kitPage()}finally{b.disabled=false}});
 }else if(kitSection==='windows'){
  const ws=data.workspace;
  pane.innerHTML=`<div class="row"><strong>已保存的布局</strong><div class="spacer"></div>
   <button class="btn" id="undoLayout" ${ws.undo?'':'disabled'}>${icon('undo-2',16)} 撤销恢复</button>
   <button class="btn primary" id="saveLayout">${icon('plus',16)} 保存当前布局</button></div>
   ${text('只移动匹配的已打开窗口。远程桌面按一个本地窗口处理，连接状态和远端桌面内容保持不变。')}
   <div class="panel">${ws.layouts.map(s=>`<div class="pref">${icon('panels-top-left')}<div class="kit-desc"><strong class="ellip">${esc(s.name)}</strong><small>${s.time} · ${s.count} 个窗口 · ${esc(s.apps)}</small></div>
   <button data-restore="${s.id}" class="btn">恢复布局</button><button class="ib" title="删除布局" data-forget="${s.id}">${icon('trash-2',16)}</button></div>`).join('')||'<div class="kit-placeholder">把应用摆到合适的位置，点击「保存当前布局」即可记录。</div>'}</div>`;
  const restore=async key=>{toast(await rpc('kit.restore',{key}));await kitPage()};
  $('#undoLayout').onclick=()=>restore('undo');
  $$('[data-restore]').forEach(b=>b.onclick=()=>restore(b.dataset.restore));
  $$('[data-forget]').forEach(b=>b.onclick=()=>confirmAction('删除布局','只删除布局记录，已打开的窗口保持原状。','删除',async()=>{await rpc('kit.remove',{key:b.dataset.forget});await kitPage()}));
  $('#saveLayout').onclick=async()=>{
    const fresh=(await rpc('kit.list',{windows:true})).windows;
    if(!fresh.length)return toast('请先打开需要保存布局的应用。');
    const el=modal('保存当前布局',`<input class="field" placeholder="布局名称，例如 远程办公" maxlength="40" id="profileName">
    <p>勾选需要恢复的窗口。最小化窗口默认不选中。</p>
    <div class="kit-picker">${fresh.map((i,j)=>`<label class="kit-pick"><input type="checkbox" value="${j}" ${i.mini?'':'checked'}>${caption(i)}</label>`).join('')}</div>
    <div class="kit-warn"></div><div class="foot"><button class="btn" data-close>取消</button><button id="saveProfile" class="btn primary">保存布局</button></div>`,'kit-dialog');
    const input=el.querySelector('#profileName');input.focus();
    const save=el.querySelector('#saveProfile');
    save.onclick=async()=>{
     const selected=[...el.querySelectorAll('input:checked')].map(b=>fresh[+b.value].key);
     save.disabled=true;try{await rpc('kit.capture',{name:input.value,selected});el.close();toast('布局已保存');await kitPage()}
     catch(e){el.querySelector('.kit-warn').textContent=e.message}finally{save.disabled=false}
    };
    input.onkeydown=e=>{if(e.key==='Enter'&&!e.isComposing)save.click()};
  };
 }else{
  pane.innerHTML=`<div class="row"><strong>应用窗口</strong>${badge('pin')}<div class="spacer"></div><button class="btn" id="refreshWindows">${icon('refresh-cw',15)} 刷新</button></div>
  ${text('置顶后可调节不透明度。取消置顶或正常退出 OrbitDesk 时恢复。部分应用和管理员窗口可能不支持。')}
  <div class="panel">${windows.map((i,j)=>`<div class="pref kit-win">${caption(i)}
   ${i.pinned?`<input aria-label="不透明度" class="kit-alpha" data-alpha="${j}" type="range" min="35" max="100" value="${i.opacity}"><span>${i.opacity}%</span>`:''}
   <button data-pin="${j}" class="btn" ${i.top&&!i.pinned?'disabled':''}>${icon(i.pinned?'pin-off':'pin',15)}${i.pinned?'取消置顶':i.top?'已置顶':'置顶'}</button></div>`).join('')||empty}</div>`;
  $('#refreshWindows').onclick=()=>kitPage();
  $$('[data-pin]').forEach(b=>b.onclick=async()=>{toast(await rpc('kit.pin',{key:windows[+b.dataset.pin].key}));await kitPage()});
  $$('[data-alpha]').forEach(slider=>{
    slider.oninput=()=>slider.nextElementSibling.textContent=slider.value+'%';
    slider.onchange=async()=>{try{await rpc('kit.opacity',{key:windows[+slider.dataset.alpha].key,value:+slider.value})}catch(e){toast(e.message);kitPage()}};
  });
 }
 $('.kit-wrap').scrollTop=next?0:top;
}
