'use strict';
let groupSeq=0;
function groupsPage(){
 root.innerHTML=`<section class="g-page"><div class="page-h"><h1>图标分组</h1><small class="muted" id="nGroups"></small><div class="spacer"></div><span id="gButtons" class="row"></span>
 <button class="btn primary" id="makeGroup">${icon('plus',17)} 新建分组</button></div><div id="groupList"></div></section>`;
 $('#makeGroup').onclick=()=>groupEdit(null);
 loadGroups();
}
const gColors=['#54dfbd','#66adff','#a996ff','#f09fd2','#f78980','#f4bb63','#97da7a','#9aabc6'];
function groupEdit(group,collector,parent,initial='basic'){
 const other=collector&&collector.id!==group?.id?collector:null;
 const host=parent||group, tab=!!(parent||group?.parent),mapped=!!group?.folder;
 let collectDocuments=!!group?.collectDocuments;
 const isNewTab=tab&&!group;
 const presets=[['图片','png jpg jpeg webp gif bmp'],['压缩包','zip 7z rar tar gz'],['表格','xlsx xls csv et'],['快捷方式','lnk url'],['文档','pdf doc docx wps md txt']];
 const swatches=[['石墨','#131822'],['深海','#0d2537'],['夜松','#0e2b27'],['葡萄','#29203c'],['咖啡','#33241d'],['黑曜','#0c0d11']];
 const tabs=[['basic',tab?'标签':'分组'],...mapped?[]:[['auto','智能规则']],['style','外观与悬停']];
 const title=group?(tab?'编辑标签':'编辑分组'):(tab?'新建标签':'新建桌面分组');
 const el=modal(title,`
 <nav class="gp-tabs">${tabs.map(([key,t])=>`<button data-part="${key}">${t}</button>`).join('')}</nav>
 <div class="gp-pane" data-pane="basic">
 <label for="gName">${tab?'标签名称':'分组名称'}</label>
 <input class="field" id="gName" maxlength="64" autofocus required placeholder="例如 常用应用" value="${esc(group?.name||'')}">
 ${mapped?`<p class="gp-map">${icon('folder-open',15)} ${esc(group.folder)}<br>只读显示文件夹中的项目，不会移动或删除原文件。</p>`:`<div class="g-tags">${['常用应用','项目文件','临时资料','截图'].map(t=>'<button>'+t+'</button>').join('')}</div>`}
 <label>标识颜色</label><div class="g-colors row">${gColors.map(c=>`<button style="background:${c}" data-color="${c}" title="${c}"></button>`).join('')}</div>
 <div class="g-rule" ${mapped?'hidden':''}>
 <div class="row"><label for="gCollect" class="spacer">自动收集桌面文档</label>
 <button id="gCollect" class="switch" role="switch" aria-describedby="gScope"></button></div>
 <p id="gScope">收集桌面上未分组的 PDF、Word、表格、演示文稿、TXT 和 Markdown 等文件，跳过子文件夹。</p>
 ${other?`<p class="g-transfer" hidden>保存后，「${esc(other.name)}」将停止自动收集，已有图标留在原分组。</p>`:''}
 </div>
 </div>
 <div class="gp-pane" data-pane="auto" hidden>
 <label for="gExt">扩展名 · 多个类型用空格或逗号分隔</label>
 <input id="gExt" type="text" class="field" maxlength="280" placeholder="例如 jpg png webp" value="${esc(group?.extensions||'')}">
 <div class="g-tags">${presets.map(([t,v])=>`<button data-preset="${v}">${t}</button>`).join('')}</div>
 <div class="gp-pair">
 <div><label for="gContains">文件名包含</label><input class="field" maxlength="96" id="gContains" value="${esc(group?.contains||'')}" placeholder="例如 合同"></div>
 <div><label for="gDays">近几天创建</label><input type="number" min="0" max="3650" class="field" id="gDays" value="${group?.days||''}" placeholder="不限"></div>
 </div>
 <p>已填条件须同时满足。仅收纳新匹配的未分组桌面文件，优先于通用文档收集。全部留空关闭规则，已收纳的图标会保留。</p>
 <label class="gp-reset" ${group?.excluded?'':'hidden'}><input type="checkbox" id="gReset"> 允许重新收纳手动移出的 ${group?.excluded||0} 个项目</label>
 </div>
 <div class="gp-pane" data-pane="style" hidden>
 <div class="gp-sample"><div><i></i><strong></strong>${icon('chevron-up',15)}</div></div>
 <div class="gp-swatches">${swatches.map(([name,c])=>`<button data-bg="${c}" title="${name}" aria-label="${name}" style="background:${c}"></button>`).join('')}</div>
 <div class="gp-pair">
 <div><label for="gOpacity">不透明度 <span></span></label><input id="gOpacity" type="range" min="35" max="100" value="${host?.opacity??94}"></div>
 <div><label for="gRadius">圆角 <span></span></label><input id="gRadius" type="range" min="0" max="28" value="${host?.radius??14}"></div>
 </div>
 <div class="gp-pair gp-toggles"><label><input id="gGlass" type="checkbox" ${host?.glass?'checked':''}> 毛玻璃背景</label><label><input id="gHover" type="checkbox" ${host?.hover?'checked':''}> 悬停展开</label></div>
 <p>本框的所有标签共用外观。开启悬停展开后，鼠标离开只保留标题栏。</p>
 </div>
 <div class="g-error"></div>
 <div class="foot"><button class="btn" data-close>取消</button><button id="gSave" class="btn primary">${group?'保存修改':tab?'创建标签':'创建分组'}</button></div>`,'gp-edit');
 const find=s=>el.querySelector(s), all=s=>el.querySelectorAll(s);
 const name=find('#gName'),submit=find('#gSave');
 const toggle=find('#gCollect'),transfer=find('.g-transfer');
 function showRule(){
  toggle.classList.toggle('on',collectDocuments);
  toggle.setAttribute('aria-checked',String(collectDocuments));
  if(transfer)transfer.hidden=!collectDocuments;
 }
 toggle.onclick=()=>{
  collectDocuments=!collectDocuments;
  if(collectDocuments&&!group&&!name.value.trim())name.value='文档';
  showRule();
 };
 showRule();
 let color=group?.color||gColors[0],background=host?.background||'#131822';
 const sample=find('.gp-sample div'), opacity=find('#gOpacity'), radius=find('#gRadius'),glass=find('#gGlass');
 function paint(){
  all('[data-bg]').forEach(b=>b.innerHTML=b.dataset.bg.toLowerCase()===background.toLowerCase()?icon('check',16):'');
  all('[data-color]').forEach(b=>b.innerHTML=b.dataset.color.toLowerCase()===color.toLowerCase()?icon('check',17):'');
  sample.style.background=background+Math.round(opacity.value*2.55).toString(16);
  sample.style.borderRadius=radius.value+'px';
  sample.style.backdropFilter=glass.checked?'blur(12px)':'none';
  sample.querySelector('i').style.background=color;
  sample.querySelector('strong').textContent=name.value.trim()||'常用应用';
  find('[for="gOpacity"] span').textContent=opacity.value+'%';
  find('[for="gRadius"] span').textContent=radius.value+' px';
 }
 function openPart(part){
  all('[data-pane]').forEach(x=>x.hidden=x.dataset.pane!==part);
  all('[data-part]').forEach(x=>x.classList.toggle('on',x.dataset.part===part));
  paint();
 }
 all('[data-part]').forEach(b=>b.onclick=()=>openPart(b.dataset.part));
 all('[data-preset]').forEach(b=>b.onclick=()=>{find('#gExt').value=b.dataset.preset;if(!group&&!name.value.trim())name.value=b.textContent;});
 all('[data-pane="basic"] .g-tags button').forEach(b=>b.onclick=()=>{name.value=b.textContent;name.focus()});
 all('[data-color]').forEach(b=>b.onclick=()=>{color=b.dataset.color;paint()});
 all('[data-bg]').forEach(b=>b.onclick=()=>{background=b.dataset.bg;paint()});
 for(const control of [opacity,radius,glass])control.oninput=paint;
 openPart(initial);
 if(initial==='basic'){name.focus();name.select()}
 submit.onclick=async()=>{
  if(!name.value.trim()){openPart('basic');name.focus();find('.g-error').textContent='请输入名称';return}
  if(!find('#gDays').checkValidity()){openPart('auto');find('#gDays').reportValidity();return}
  submit.disabled=true;
  try{
   await rpc(group?'fences.edit':isNewTab?'fences.newTab':'fences.create',{id:group?.id||parent?.id||'',name:name.value.trim(),color,collectDocuments,background,
    extensions:find('#gExt').value,contains:find('#gContains').value,days:+find('#gDays').value,resetExcluded:find('#gReset').checked,
    opacity:+opacity.value,radius:+radius.value,glass:glass.checked,hover:find('#gHover').checked});
   el.close();toast(group?'已保存修改':tab?'标签已添加':'已在桌面创建分组，可直接拖入文件');
   if(!group&&!tab&&$('#groupList'))$('#groupList').scrollTop=0;
  }catch(e){find('.g-error').textContent=e.message;submit.disabled=false}
 };
 name.onkeydown=e=>{if(e.key==='Enter'&&!e.isComposing)submit.click()};
}
async function gLayouts(){
 const el=modal('分组布局快照',`<p>保存各个分组框的位置、大小、外观、显示状态和活动标签。恢复布局不会改动文件或分组成员。</p><div class="row"><input class="field" maxlength="64" placeholder="例如 双屏办公" autofocus><button class="btn primary" id="gp-save-layout">保存当前</button></div><div class="gp-history"></div><div class="g-error"></div>`,'gp-edit');
 const history=el.querySelector('.gp-history'),name=el.querySelector('input'),save=el.querySelector('#gp-save-layout'),error=el.querySelector('.g-error');
 async function refresh(){
  const list=await rpc('fences.layouts');
  history.innerHTML=list.map(s=>`<div class="row"><div class="spacer"><strong class="ellip">${esc(s.name)}</strong><small class="muted">${esc(s.time)} · 匹配 ${s.matched} / ${s.count} 个分组框</small></div><button class="btn" ${s.matched?'':'disabled'}>恢复</button><button class="ib" title="删除快照">${icon('trash-2',16)}</button></div>`).join('')||'<p>尚未保存布局快照</p>';
  Array.from(history.children).forEach((row,i)=>{
   if(!list[i])return;
   const {id:layout,name,matched}=list[i];
   row.querySelector('.btn').onclick=()=>confirmAction('恢复布局',`将 ${matched} 个现有分组框恢复到「${name}」的布局？`,'恢复',async()=>{
    const n=await rpc('fences.restoreLayout',{layout});el.close();toast('已恢复 '+n+' 个分组框')
   },false);
   row.querySelector('.ib').onclick=()=>confirmAction('删除快照',`删除「${name}」快照？当前布局将保持不变。`,'删除',async()=>{await rpc('fences.forgetLayout',{layout});refresh()});
  });
 }
 save.onclick=async()=>{
  save.disabled=true;error.textContent='';
  try{await rpc('fences.snapshot',{name:name.value.trim()});name.value='';await refresh()}
  catch(e){error.textContent=e.message}finally{save.disabled=false}
 };
 name.onkeydown=e=>{if(e.key==='Enter'&&!e.isComposing)save.click()};
 try{await refresh()}catch(e){error.textContent=e.message}
}
function groupIllustration(){
 return `<div class="g-example"><div class="g-example-inner">${[['开发环境',['square-terminal','code-xml','database','git-branch','container','globe']],['项目文件',['folder','file-code-2','file-text']]].map(([title,icons])=>`<div class="mini"><div class="mini-title"><i></i>${title}<span class="spacer"></span>${icon('chevron-up',14)}</div><div class="mini-grid">${icons.map((ic,i)=>`<span style="color:${gColors[i]}">${icon(ic,24)}</span>`).join('')}</div></div>`).join('')}</div></div>
 <div class="g-intro"><h2>把常用图标放在一起</h2><p>将桌面图标拖进分组框，原处的图标就会隐藏。拖回桌面空白处即可还原。</p>
 <button class="btn primary" id="firstGroup">${icon('plus',17)} 创建第一个分组</button></div>`;
}
function gBtn(action,ic,title,txt=''){return `<button class="${txt?'btn':'ib'}" data-ga="${action}" title="${title}" aria-label="${title}">${icon(ic,16)}${txt}</button>`}
async function loadGroups(){
 const current=++groupSeq;
 const [list,status]=await Promise.all([rpc('fences.list'),rpc('fences.status').catch(()=>'')]);
 if(page!=='groups'||current!==groupSeq)return;
 const area=$('#groupList'),top=area.scrollTop;
 const roots=list.filter(g=>!g.parent).reverse();
 $('#nGroups').textContent=roots.length?roots.length+' 个分组':'';
 const hasShown=roots.some(g=>g.visible);
 const collector=list.find(g=>g.collectDocuments);
 $('#makeGroup').onclick=()=>groupEdit(null,collector);
 const warning=typeof status==='string'&&status.trim()?`<div class="g-warning" role="status">${icon('triangle-alert',16)}<span>${esc(status)}</span></div>`:'';
 $('#gButtons').innerHTML=roots.length?gBtn('layouts','panels-top-left','位置、显示状态和外观','布局快照')+gBtn('all',hasShown?'eye-off':'eye',hasShown?'隐藏全部分组，恢复桌面图标':'显示全部分组',hasShown?'隐藏所有分组':'显示所有分组'):'';
 $('#gButtons').onclick=e=>{
  const action=e.target.closest('[data-ga]')?.dataset.ga;
  if(action==='all')rpc('fences.all',{visible:!hasShown});
  if(action==='layouts')gLayouts();
 };
 if(!roots.length){
  area.innerHTML=`${warning}<div class="panel g-empty">${groupIllustration()}</div><p class="g-hint">${icon('shield-check',16)} 未分组的图标照常显示。其他文件夹中的项目只添加入口，原文件保留在原处。</p>`;
  $('#firstGroup').onclick=()=>groupEdit(null);return;
 }
 const cards=roots.map(host=>{
  const tabs=[host,...list.filter(g=>g.parent===host.id)];
  const g=tabs.find(t=>t.id===host.active)||host;
  return {host,g,tabs};
 });
 const views=new Map(Array.from(area.querySelectorAll('.g-card')).map(card=>[card.dataset.id,{tab:card.dataset.active,left:card.querySelector('.gp-strip').scrollLeft,pos:card.querySelector('.g-items').scrollTop}]));
 area.innerHTML=`${warning}<div class="g-hint">${icon('info',16)} 图标拖进分组后，桌面原处自动隐藏。拖回桌面空白处即可还原。</div>
 <div class="group-grid">${cards.map(({host,g,tabs})=>`<div class="panel g-card" data-id="${esc(host.id)}" data-active="${esc(g.id)}">
 <div class="row g-heading"><i style="background:${host.color}"></i><b class="ellip" title="${esc(host.name)}">${esc(host.name)}</b><small class="muted">${g.count}</small>
 ${g.collectDocuments?'<button class="g-auto" data-ga="edit" title="已开启自动收集桌面文档，点击修改">自动收集</button>':''}<div class="spacer"></div>
 ${gBtn('style','palette','外观与悬停')+gBtn('show',host.visible?'eye':'eye-off',host.visible?'隐藏分组，恢复桌面图标':'显示分组，收起对应的桌面图标')+gBtn('locate','locate-fixed','在主屏重新定位并展开')+gBtn('editHost','pencil','编辑分组')+gBtn('delete','trash-2','解散整个分组')}</div>
 <div class="gp-bar"><div class="gp-strip">${tabs.map((t,i)=>`<button data-slot="${i}" class="${g===t?'on':''}" title="${esc(t.name)}">${t.folder?icon('folder',13):''}<span class="ellip">${esc(tabs.length===1?'主标签':t.name)}</span></button>`).join('')}</div>
 ${gBtn('newTab','plus','创建新标签','标签')+gBtn('map','folder-sync','只读映射到新的标签页','映射')}</div>
 <div class="gp-data">${g.folder?`<span class="ellip" title="${esc(g.folder)}">只读 · ${esc(g.folder)}</span>`:`<button class="gp-smart ${g.extensions||g.contains||g.days?'on':''}" data-ga="rule">${icon('list-filter',15)}<span class="ellip">${esc([g.extensions,g.contains&&'含「'+g.contains+'」',g.days?'近 '+g.days+' 天':''].filter(Boolean).join(' · ')||'智能规则')}</span></button>`}<div class="spacer"></div>${g.parent?(gBtn('edit','pencil','编辑标签')+gBtn('removeTab','x',g.folder?'取消映射':'删除标签')):host.hover?'<small>悬停展开</small>':''}</div>
 <div class="g-items">${g.items.length?g.items.map(item=>`<button class="g-item" title="${esc(item.display||item.path)}"><img alt="" width="32" height="32" src="${esc(item.icon)}"><span class="ellip ${item.missing?'lost':''}">${esc(item.name)}</span></button>`).join(''):'<span class="g-none">'+icon('folder-plus',24)+(g.folder?esc(g.status||'暂无可见项目'):g.collectDocuments?'新放到桌面的文档会自动出现在这里':'选择图标或将文件拖入桌面分组框')+'</span>'}</div>
 <div class="g-actions">${g.folder?gBtn('openFolder','folder-open','打开映射文件夹','打开文件夹')+(g.count>g.items.length?'<small>预览前 48 项 · 桌面最多 500 项</small>':''):gBtn('desktop','monitor','从桌面批量添加','选桌面图标')+gBtn('files','file-plus','选择文件或快捷方式','文件')+gBtn('folder','folder-plus','选择文件夹','文件夹')}<span class="spacer"></span><small class="muted">${host.visible?'显示中':'已隐藏'}</small></div></div>`).join('')}</div>
 <p class="g-hint">${icon('shield-check',16)} 映射会在只读标签中显示文件夹内容。删除标签或解散分组都会保留原文件。</p>`;
 $$('.g-card').forEach((card,i)=>{
  const {g:group,host,tabs}=cards[i],id=group.id;
  const view=views.get(host.id),strip=card.querySelector('.gp-strip');
  if(view?.tab===id){strip.scrollLeft=view.left;card.querySelector('.g-items').scrollTop=view.pos}
  else{const b=strip.querySelector('.on');strip.scrollLeft=b.offsetLeft-strip.offsetLeft-strip.clientWidth/2+b.offsetWidth/2}
  card.onclick=async e=>{
   const op=e.target.closest('[data-ga]')?.dataset.ga;
   const slot=e.target.closest('[data-slot]')?.dataset.slot;
   if(slot!==undefined){if(tabs[+slot]!==group)await rpc('fences.selectTab',{id:tabs[+slot].id});return}
   if(op==='editHost'||op==='style')groupEdit(host,collector,null,op==='style'?'style':'basic');
   else if(op==='edit'||op==='rule')groupEdit(group,collector,group.parent?host:null,op==='rule'?'auto':'basic');
   else if(op==='newTab')groupEdit(null,collector,host);
   else if(op==='map'){if(await rpc('fences.map',{id:host.id}))toast('已创建只读文件夹标签')}
   else if(op==='openFolder')await rpc('fences.openFolder',{id});
   else if(op==='removeTab')confirmAction(group.folder?'取消映射':'删除标签',`移除「${group.name}」标签？所有原文件保留，普通标签的桌面图标将还原。`,'移除',()=>rpc('fences.delete',{id}));
   else if(op==='show')await rpc('fences.show',{id:host.id,visible:!host.visible});
   else if(op==='locate'){await rpc('fences.locate',{id:host.id});toast('已在主屏重新定位分组框')}
   else if(op==='delete')confirmAction('解散整个分组',`确定解散「${host.name}」及其所有标签吗？相关桌面图标将恢复，所有文件和快捷方式都会保留。`,'解散',()=>rpc('fences.delete',{id:host.id}));
   else if(op==='desktop')chooseDesktop(group,list.filter(t=>!t.folder));
   else if(op==='files'||op==='folder')await rpc('pick.'+op,{id});
  };
  card.querySelectorAll('.g-item').forEach((b,j)=>b.onclick=()=>manageItem(group,group.items[j]));
 });
 area.scrollTop=top;
}
function manageItem(g,item){
 const d=modal(item.name,`<p style="word-break:break-all;user-select:text">${esc(item.display||item.path)}</p>${g.folder?'<p>这是只读映射。管理文件请打开所在位置。</p>':item.missing?'<p>该路径不可用，原文件可能已移动。</p>':'<p>移除后保留原文件。桌面图标会在原处恢复显示，也可直接从分组框拖回桌面空白处。</p>'}
 <div class="foot"><button class="btn danger" id="unlink">从分组移除</button><span class="spacer"></span>${item.missing?'':'<button class="btn" id="loc">所在位置</button><button class="btn primary" id="launch">打开</button>'}</div>`);
 if(g.folder)d.querySelector('#unlink').remove();
 [['unlink','remove'],['launch','open'],['loc','reveal']].forEach(([key,cmd])=>{
  const btn=d.querySelector('#'+key);if(btn)btn.onclick=()=>{d.close();rpc('fences.'+cmd,{id:g.id,path:item.path})}
 });
}
async function chooseDesktop(group,list){
 const d=modal('选择桌面图标',`<input class="field" placeholder="搜索名称或现有分组" id="desktopFilter" autofocus>
 <p>每个图标只能属于一个分组。选中已有分组的图标后，会将它移入「${esc(group.name)}」。</p>
 <div class="desktop-list"><p>正在读取桌面…</p></div><div class="g-error"></div>
 <div class="foot"><button class="btn" id="selectVisible">全选当前</button><div class="spacer"></div><button class="btn" data-close>取消</button><button class="btn primary" id="acceptDesktop" disabled>添加到分组</button></div>`,'desktop-picker');
 try{
  const items=await rpc('fences.desktop');if(!d.open)return;
  const owners=new Map(),picked=new Set();
  for(const owner of list)for(const item of owner.items)owners.set(item.path.toLowerCase(),owner);
  const current=it=>owners.get(it.path.toLowerCase());
  const filter=d.querySelector('input'),container=d.querySelector('.desktop-list'),add=d.querySelector('#acceptDesktop');
  const refresh=()=>{
   const term=filter.value.trim().toLowerCase();
   const matches=items.filter(it=>(it.name+' '+(current(it)?.name||'')).toLowerCase().includes(term));
   const rendered=matches.filter(it=>current(it)?.id!==group.id);
   const selected=rendered.every(it=>picked.has(it.path));
   const all=d.querySelector('#selectVisible');all.disabled=!rendered.length;
   all.textContent=selected&&rendered.length?'取消全选':'全选当前';
   all.onclick=()=>{rendered.forEach(it=>selected?picked.delete(it.path):picked.add(it.path));refresh()};
   container.innerHTML=matches.map(it=>{
    const owner=current(it),exists=owner?.id===group.id,checked=picked.has(it.path);
    const badge=owner?`<small class="ellip">${exists?'已添加':esc(owner.name)}</small>`:'';
    const tip=owner&&!exists?'当前分组「'+owner.name+'」，选中后移入「'+group.name+'」\n':'';
    return `<button title="${esc(tip+(it.display||it.path))}" class="${checked?'checked':''}" ${exists?'disabled':''}><img src="${esc(it.icon)}" alt="" width="24" height="24"><span class="ellip">${esc(it.name)}</span><div class="spacer"></div>${badge}${exists?'':icon(checked?'circle-check':'circle',16)}</button>`;
   }).join('')||'<p>没有符合条件的桌面项目</p>';
   container.querySelectorAll('button').forEach((b,i)=>b.onclick=()=>{const path=matches[i].path;picked.has(path)?picked.delete(path):picked.add(path);refresh()});
   const moving=[...picked].some(path=>owners.has(path.toLowerCase()));
   add.disabled=!picked.size;add.textContent=picked.size?(moving?'移入 ':'添加 ')+picked.size+' 项':'添加到分组';
  };
  filter.oninput=refresh;refresh();filter.focus();
  add.onclick=async()=>{
   add.disabled=true;
   try{await rpc('fences.add',{id:group.id,paths:[...picked]});d.close();toast('已放入「'+group.name+'」'+(group.visible?'':'，该分组当前已隐藏'))}
   catch(e){d.querySelector('.g-error').textContent=e.message;add.disabled=false}
  };
 }catch(e){d.querySelector('.g-error').textContent=e.message}
}
