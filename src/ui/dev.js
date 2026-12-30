(function() {
  'use strict';
  const tools = {
    json:['braces','JSON'],
    base64:['binary','Base64'],
    url:['link-2','URL'],
    time:['clock-3','时间戳'],
    uuid:['fingerprint','UUID']
  };
  let active='json', section, work, timer;
  let memory=Object.create(null);
  const here=sel=>section.querySelector(sel);
  const action=(name,label,key,cls='ib',show=false)=>`<button class="${cls}" data-dv="${key}" aria-label="${label}" title="${label}">${icon(name,16)}${show?label:''}</button>`;
  const option=(key,value,selected)=>`<option value="${key}" ${selected===key?'selected':''}>${value}</option>`;
  const samples={
    json:'{"project":"OrbitDesk","active":true,"build":42,"items":["任务","笔记"],"id":9007199254740993}',
    base64:'Hello, 世界 👋',
    url:'搜索工具 + Windows / 2026?'
  };

  // Validate with the JS parser, but format the tokens themselves to keep large integers,
  // exponent notation, object member order, escaped strings and duplicate keys intact.
  function formatJson(raw, indent) {
    JSON.parse(raw);
    let depth=0, result='', previous='';
    const newline=()=>indent?'\n'+indent.repeat(depth):'';
    const tokens=raw.matchAll(/"(?:[^"\\]|\\.)*"|[{}\[\],:]|[^\s{}\[\],:"]+/g);
    for(const [token] of tokens) {
      const closing=token===']'||token==='}';
      if(closing) depth--;
      const empty=closing && (previous==='[' || previous==='{');
      if (!empty && (closing || previous===',' || previous==='[' || previous==='{')) result+=newline();
      result+=token===':'&&indent?': ':token;
      if (token==='{'||token==='[') depth++;
      if(depth>2048 || result.length>8000000)throw Error('嵌套层数或格式化结果过大，请缩小输入。');
      previous=token;
    }
    return result;
  }
  function base64(raw, reverse, safe) {
    if(reverse) {
      let str=raw.replace(/\s+/g,'');
      if(safe) str=str.replaceAll('-','+').replaceAll('_','/');
      let bytes;
      try { bytes=Uint8Array.from(atob(str),c=>c.charCodeAt(0)); }
      catch (_) {throw Error('Base64 无效，请检查字符、填充或 URL 安全模式。');}
      try {return new TextDecoder('utf-8',{fatal:true,ignoreBOM:true}).decode(bytes);}
      catch (_) {throw Error('无法将二进制结果解码为 UTF-8 文本。');}
    }
    const bytes=new TextEncoder().encode(raw);
    let binary='';
    for(let i=0;i<bytes.length;i+=8192) binary+=String.fromCharCode(...bytes.subarray(i,i+8192));
    const out=btoa(binary);
    return safe?out.replaceAll('+','-').replaceAll('/','_').replace(/=+$/,''):out;
  }
  function convert(raw,key,reverse,setting) {
    if(raw.length>2000000) throw Error('输入超过 200 万字符，请拆分后处理。');
    if(key==='json')return formatJson(raw,reverse?'':setting==='tab'?'\t':' '.repeat(+setting));
    if(key==='base64')return base64(raw,reverse,setting==='safe');
    try {
      if(setting==='uri')return reverse?decodeURI(raw):encodeURI(raw);
      return reverse?decodeURIComponent(raw):encodeURIComponent(raw);
    } catch (_) {throw Error('URL 编码无效，请检查百分号与 UTF-8 转义。');}
  }
  function converters(data) {
    const key=active;
    const json=key==='json';
    const opts=json?[['2','2 空格'],['4','4 空格'],['tab','Tab']]:key==='base64'?[['normal','标准 Base64'],['safe','URL 安全模式']]:[['component','参数值'],['uri','完整 URL']];
    const modes=json?['格式化','压缩']:['编码','解码'];
    work.innerHTML=`<div class="row dv-controls"><div class="dv-seg">${modes.map((m,i)=>`<button data-mode="${i}">${m}</button>`).join('')}</div>
       <select class="dv-select" aria-label="${json?'缩进':'转换规则'}">${opts.map(([k,v])=>option(k,v,data.setting)).join('')}</select>
       <div class="spacer"></div>${action('book-open','填入示例','sample','btn',true)}
       </div>
       <div class="dv-duo"><div class="panel dv-area">
       <div class="row dv-bar"><strong>输入</strong><small class="dv-size"></small><div class="spacer"></div>${action('eraser','清空','clear')}</div>
       <textarea aria-label="输入" class="dv-src" spellcheck="false" placeholder="${json?'粘贴 JSON，自动校验并转换…':'输入或粘贴待转换的文本…'}"></textarea></div>
       <div class="panel dv-area">
       <div class="row dv-bar"><strong>结果</strong><small class="dv-size"></small><div class="spacer"></div>
       ${action('arrow-left-right','将结果移到输入区并反向转换','swap')}${action('copy','复制结果','copy','ib',true)}</div>
       <textarea class="dv-result" aria-label="结果" spellcheck="false" placeholder="转换结果将显示在这里" readonly></textarea></div></div>
       <div class="dv-status" role="status"></div>`;
    const input=here('.dv-src'), output=here('.dv-result'), status=here('.dv-status'), select=here('select');
    const swap=here('[data-dv=swap]'), copy=here('[data-dv=copy]'), sample=here('[data-dv=sample]');
    const sizes=work.querySelectorAll('.dv-size');
    const buttons=work.querySelectorAll('[data-mode]');
    const stat=(msg,err=false)=>{
      status.classList.toggle('dv-error',err);
      status.textContent=msg;
      status.title=msg;
    };
    function run() {
      clearTimeout(timer);
      const reverse=!!data.reverse;
      buttons.forEach((b,i)=>b.setAttribute('aria-pressed',String(Boolean(i)===reverse)));
      select.disabled=json && reverse;
      data.setting=select.value;
      sample.disabled=!!input.value;
      data.source=input.value;
      sizes[0].textContent=input.value ? new TextEncoder().encode(input.value).length.toLocaleString()+' B':'';
      output.value='';
      const info=json?'保留原始数字精度和字段顺序。':'以 UTF-8 处理文本。';
      if(!input.value)stat(info);
      else {
        try {
          output.value=convert(input.value,key,reverse,data.setting);
          stat(json?'JSON 校验通过  ·  '+info:'转换完成  ·  '+info);
        } catch(e) {
          stat((e instanceof SyntaxError?'JSON 无效 · ':'')+e.message,true);
        }
      }
      sizes[1].textContent=output.value ? new TextEncoder().encode(output.value).length.toLocaleString()+' B':'';
      swap.disabled=copy.disabled=!output.value;
    }
    input.value=data.source||'';
    input.oninput=()=>{
      data.source=input.value;
      clearTimeout(timer);
      sample.disabled=!!input.value;
      if(input.value.length<100000)run();
      else{
        copy.disabled=swap.disabled=true;
        output.value='';
        stat('正在转换…');
        timer=setTimeout(run,200);
      }
    };
    input.onkeydown=e=>{if(e.key==='Enter' && e.ctrlKey && !e.isComposing){e.preventDefault();run();}};
    buttons.forEach((b,i)=>b.onclick=()=>{data.reverse=Boolean(i);run();});
    select.onchange=run;
    swap.onclick=()=>{input.value=output.value;data.reverse=!data.reverse;run();};
    copy.onclick=()=>copyText(output.value);
    here('[data-dv=clear]').onclick=()=>{input.value='';run();input.focus();};
    sample.onclick=()=>{input.value=!json && data.reverse?convert(samples[key],key,false,select.value):samples[key];run();};
    run();
  }
  function timestamps(data) {
    const zone=Intl.DateTimeFormat().resolvedOptions().timeZone||'本地时区';
    const fields=[['Unix 秒','seconds'],['Unix 毫秒','millis'],['本地时间','local'],['UTC · ISO 8601','iso']];
    work.innerHTML=`<div class="dv-scroll">
      <div class="panel dv-clock">
       <div class="row dv-line"><label for="dv-unix">Unix 时间戳</label><input id="dv-unix" inputmode="numeric" autocomplete="off" placeholder="输入秒或毫秒">
         <select aria-label="时间单位">${[['auto','自动判断'],['s','秒'],['ms','毫秒']].map(([k,v])=>option(k,v,data.unit)).join('')}</select>
         ${action('clock-3','现在','now','btn primary',true)}</div>
       <div class="row dv-line"><label for="dv-date">本地日期时间</label><input id="dv-date" type="datetime-local" min="0001-01-01T00:00" max="9999-12-31T23:59:59.999" step="0.001"><small>${esc(zone)}</small></div>
       <div class="dv-status" role="status"></div>
      </div>
      <div class="panel dv-values">${fields.map(([label,key])=>`<div class="row dv-line"><span>${label}</span><code data-field="${key}"></code>
        ${action('copy','复制'+label,key)}</div>`).join('')}</div></div>`;
    const unix=here('#dv-unix'), local=here('#dv-date'), unit=here('select'), status=here('.dv-status');
    const pad=(n,len=2)=>String(n).padStart(len,'0');
    function set(ms,fromDate=false,fromUnix=false) {
      const d=new Date(ms);
      const valid=Number.isFinite(ms)&&d.getFullYear()>=1&&d.getFullYear()<=9999;
      const text=valid?`${pad(d.getFullYear(),4)}-${pad(d.getMonth()+1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}.${pad(d.getMilliseconds(),3)}`:'';
      const keys=valid?[String(Math.floor(ms/1000)),String(ms),text.replace('T',' '),d.toISOString()]:[];
      if(!fromDate)local.value=text;
      if(!fromUnix) {
        unix.value=valid?String(ms):'';
        unit.value='ms';
      }
      if(valid) {data.ms=ms; data.unit=unit.value; data.unix=unix.value;}
      status.classList.toggle('dv-error',!valid);
      status.textContent=valid ? (unit.value==='auto'?'自动判断中，绝对值小于 1000 亿的整数按秒计算。':'修改任意输入框即可同步转换。'):'请输入有效的整数时间戳或日期。';
      fields.forEach(([,key],i)=>{
        const el=here(`[data-field="${key}"]`), copy=here(`[data-dv="${key}"]`);
        el.textContent=keys[i]||'—';
        copy.disabled=!valid;
        copy.onclick=()=>copyText(keys[i]);
      });
    }
    function fromUnix() {
      const n=unix.value.trim();
      const seconds=unit.value==='s'||(unit.value==='auto'&&Math.abs(Number(n))<1e11);
      set(/^[+-]?\d+$/.test(n)? Number(n)*(seconds?1000:1):NaN,false,true);
    }
    unix.oninput=unit.onchange=fromUnix;
    local.oninput=()=>set(new Date(local.value).getTime(),true);
    here('[data-dv=now]').onclick=()=>set(Date.now());
    unix.value=data.unix??String(Date.now());
    fromUnix();
  }
  function uuidV4() {
    if(typeof crypto.randomUUID==='function')return crypto.randomUUID();
    const bytes=crypto.getRandomValues(new Uint8Array(16));
    bytes[6]=(bytes[6]&15)|64;
    bytes[8]=(bytes[8]&63)|128;
    return Array.from(bytes,(n,i)=>([4,6,8,10].includes(i)?'-':'')+n.toString(16).padStart(2,'0')).join('');
  }
  function uuids(data) {
    work.innerHTML=`<div class="row dv-controls">
      <label class="row">数量<input aria-label="生成数量" type="number" value="${data.count||1}" min="1" max="1000" step="1"></label>
      <label class="row"><input type="checkbox" id="dv-upper" ${data.upper?'checked':''}>大写</label>
      <label class="row"><input type="checkbox" id="dv-compact" ${data.compact?'checked':''}>去掉连字符</label><div class="spacer"></div>
      ${action('refresh-cw','重新生成','generate','btn primary',true)}</div>
      <div class="panel dv-area"><div class="row dv-bar"><strong>UUID v4</strong><small class="dv-size"></small><div class="spacer"></div>
      ${action('copy','复制全部','copy','ib',true)}</div><textarea class="dv-result" aria-label="UUID v4 结果" readonly spellcheck="false"></textarea></div>
      <div class="dv-status">一次生成 1 到 1,000 个随机 UUID，每行一个。</div>`;
    const input=here('[type=number]'), output=here('.dv-result'), upper=here('#dv-upper'), compact=here('#dv-compact');
    function display() {
      data.upper=upper.checked; data.compact=compact.checked;
      let out=data.ids.join('\n');
      if(data.upper)out=out.toUpperCase();
      if(data.compact)out=out.replaceAll('-','');
      output.value=out;
      here('.dv-size').textContent=data.ids.length+' 个';
    }
    function generate() {
      if(!input.value||!input.checkValidity()){toast('请输入 1 到 1,000 之间的整数');input.select();return;}
      data.count=+input.value;
      data.ids=Array.from({length:data.count},uuidV4);
      display();
    }
    here('[data-dv=generate]').onclick=generate;
    here('[data-dv=copy]').onclick=()=>copyText(output.value);
    input.onkeydown=e=>{if(e.key==='Enter')generate();};
    upper.onchange=compact.onchange=display;
    if(!data.ids)generate(); else display();
  }
  function tab(key) {
    clearTimeout(timer);
    active=key;
    const data=memory[key] ||= {};
    section.querySelectorAll('[data-tool]').forEach(button=>button.setAttribute('aria-pressed',button.dataset.tool===key));
    if(key==='time')timestamps(data);
    else if(key==='uuid')uuids(data);
    else converters(data);
  }
  window.developerTools=()=>{
    section=document.createElement('section');
    section.className='dv';
    section.innerHTML=`<div class="page-h"><h1>开发工具</h1><div class="spacer"></div>
      <span class="dv-privacy">${icon('shield-check',15)}仅在本机内存中处理</span></div>
      <div class="dv-tabs">${Object.entries(tools).map(([key,[name,label]])=>`<button data-tool="${key}">${icon(name,16)}${label}</button>`).join('')}</div>
      <div class="dv-work"></div>`;
    document.getElementById('root').replaceChildren(section);
    work=here('.dv-work');
    section.querySelectorAll('[data-tool]').forEach(button=>button.onclick=()=>tab(button.dataset.tool));
    tab(active);
  };
})();
