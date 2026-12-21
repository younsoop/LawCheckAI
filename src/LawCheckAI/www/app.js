'use strict';
const $=id=>document.getElementById(id);
const cmds=[['쳇근거_','법령·지침 근거 확인 및 맞춤법'],['쳇공문_','공문 문안 검토 및 맞춤법']];
const bridge=window.chrome?.webview; const send=(type,data={})=>{if(bridge)bridge.postMessage({type,...data});else $('notice').textContent='화면 미리보기입니다. Windows 앱에서 실제 연결을 이용하세요.';};
let items=[],active=0,lookupTimer,lastSettings=null;
let savedReviewCommand='쳇근거_',savedReviewScope='paragraph',captureOverride=false;
function modeFrom(raw){return raw.startsWith('쳇공문_')?'쳇공문_':raw.startsWith('쳇근거_')?'쳇근거_':null;}
function rememberMode(command=savedReviewCommand,scope=$('reviewScope').value){
  savedReviewCommand=modeFrom(command)||savedReviewCommand;
  savedReviewScope=scope==='document'?'document':'paragraph';
  if(lastSettings){lastSettings.settings.defaultCommand=savedReviewCommand;lastSettings.settings.defaultReviewScope=savedReviewScope;}
  send('rememberReviewMode',{command:savedReviewCommand,scope:savedReviewScope});
}
$('reviewScope').onchange=()=>rememberMode();
$('pasteStatusButton').onclick=()=>send('pasteStatus');
$('pasteLogButton').onclick=()=>send('openPasteLog');
function formatIndex(d){return (d.snapshotReused?'저장 색인 유지':'색인 완료')+' · 파일 '+d.files+'개 · 단락 '+d.chunks+'개 · 재사용 '+d.reused+'개 · 새로 읽음 '+d.read+'개 · 제외 '+d.skipped+'개'+(d.indexedAt?' · 색인 시각 '+d.indexedAt:'')+(d.persistent?' · 암호화 저장됨':'')+(d.limited?' · 일부 검색 한도 도달':'')+(d.blankParts?'\n텍스트 없음: '+d.blankParts+'개 추출 구간 (빈 페이지·스캔 등)\n'+(d.fileStats||[]).filter(f=>f.blankParts>0).map(f=>f.file.replace(/\.pdf$/i,'')+' : '+f.blankParts+'개').join('\n'):'')+((d.fileStats||[]).some(f=>Number.isInteger(f.chunks))?'\n파일별 색인 단락\n'+d.fileStats.map(f=>f.file.replace(/\.pdf$/i,'')+' : '+(f.chunks??0)+'개').join('\n'):'')+((d.warnings||[]).length?'\n'+d.warnings.join('\n'):'');}
function showOcState(d){
  const label=d.ocSaved?'암호화 저장됨 · 재실행 시 자동 사용':d.ocLoadError?'저장된 OC 불러오기 실패 · 다시 입력하세요':d.hasOc?'환경변수 또는 이번 실행 값 사용 중':'OC 미설정';
  $('ocStatus').textContent=(d.message?d.message+' / ':'')+label;
  $('oc').placeholder=d.ocSaved?'등록됨 (변경할 경우에만 입력)':'국가법령정보 공동활용 인증값';
}
$('saveOc').onclick=()=>{const oc=$('oc').value.trim();if(!oc){$('ocStatus').textContent='저장할 OC 인증값을 입력하세요.';return;}send('saveOc',{oc});$('oc').value='';};
$('clearOc').onclick=()=>{send('clearOc');$('oc').value='';};

let savedGuidelineFolder='',indexPending=false;
let writingPending=false;
function endWriting(){writingPending=false;for(const id of ['chooseWritingFolder','buildWriting','rebuildWriting','clearWriting','saveProofreading'])$(id).disabled=false;$('cancelWriting').disabled=true;}
function buildWriting(force){if(writingPending)return;const folder=$('writingFolder').value;if(!folder){$('writingIndexStatus').textContent='참고자료 폴더를 먼저 선택하세요.';return;}writingPending=true;for(const id of ['chooseWritingFolder','buildWriting','rebuildWriting','clearWriting','saveProofreading'])$(id).disabled=true;$('cancelWriting').disabled=false;$('writingIndexStatus').textContent='공문 참고자료 색인 중…';send('buildWriting',{folder,force});}
$('chooseWritingFolder').onclick=()=>send('chooseWritingFolder');
$('buildWriting').onclick=()=>buildWriting(false);
$('rebuildWriting').onclick=()=>buildWriting(true);
$('cancelWriting').onclick=()=>send('cancel');
$('clearWriting').onclick=()=>send('clearWriting');
$('openWritingFolder').onclick=()=>send('openWritingFolder');
$('checkUpdate').onclick=()=>send('checkUpdate');
$('lawApiDiagnosis').onclick=()=>{$('lawApiDiagnosis').disabled=true;$('lawApiDiagnosisResult').textContent='법제처 API 확인 중…';send('lawApiDiagnosis');};
$('lawIpHistory').onclick=()=>send('lawIpHistory');
$('reviewDiagnostics').onclick=()=>send('reviewDiagnostics');
$('openUpdateLog').onclick=()=>send('openUpdateLog');
$('localAiStatus').onclick=()=>send('localAiStatus',{localModel:$('localModel').value.trim()});
$('localAiRepair').onclick=()=>send('localAiRepair',{localModel:$('localModel').value.trim()});
$('saveProofreading').onclick=()=>send('saveProofreading',{ai:$('proofreadAi').checked,rules:$('userProofreadRules').value});

function buildGuidelines(force){
  if(indexPending)return;
  const folder=$('guidelineFolder').value;
  if(!folder){$('guidelineIndexStatus').textContent='지침 폴더를 먼저 선택하세요.';return;}
  indexPending=true;for(const id of ['chooseGuidelineFolder','buildGuidelines','rebuildGuidelines'])$(id).disabled=true;$('cancelGuidelines').disabled=false;
  $('guidelineIndexStatus').textContent='지침 파일 색인 중…';send('buildGuidelines',{folder,force});
}
function endGuidelineBuild(){indexPending=false;for(const id of ['chooseGuidelineFolder','buildGuidelines','rebuildGuidelines'])$(id).disabled=false;$('cancelGuidelines').disabled=true;}
$('chooseGuidelineFolder').onclick=()=>send('chooseGuidelineFolder');
$('buildGuidelines').onclick=()=>buildGuidelines(false);
$('rebuildGuidelines').onclick=()=>buildGuidelines(true);
$('cancelGuidelines').onclick=()=>send('cancel');
const defaultHotkeys=['Ctrl+Shift+F9','Ctrl+Shift+F10','Ctrl+Shift+F11'];
let currentHotkeys=defaultHotkeys.slice(),hotkeyPending=false;
let externalOptions={externalAutoReview:false,externalOutput:'show',externalSelectionInsert:false,externalBoxFormat:'rtf-mono',externalStyleAuto:true,externalWidthMode:'auto',externalWidthMm:170,externalKeepTogether:true};
function fillExternalOptions(){ $('externalAutoReview').checked=externalOptions.externalAutoReview; $('externalOutput').value=externalOptions.externalOutput; $('externalSelectionInsert').checked=externalOptions.externalSelectionInsert; $('externalBoxFormat').value=externalOptions.externalBoxFormat; $('externalStyleAuto').checked=externalOptions.externalStyleAuto; $('externalWidthMode').value=externalOptions.externalWidthMode; $('externalWidthMm').value=String(externalOptions.externalWidthMm); $('externalKeepTogether').checked=externalOptions.externalKeepTogether; showWidthCustom(); }
function readExternalOptions(d){externalOptions={externalAutoReview:!!d.externalAutoReview,externalOutput:d.externalOutput==='insert'?'insert':'show',externalSelectionInsert:!!d.externalSelectionInsert,externalBoxFormat:['rtf-mono','rtf-color','rtf-basic','text'].includes(d.externalBoxFormat)?d.externalBoxFormat:'rtf-mono',externalStyleAuto:d.externalStyleAuto!==false,externalWidthMode:['auto','portrait','landscape','custom'].includes(d.externalWidthMode)?d.externalWidthMode:'auto',externalWidthMm:Number.isInteger(d.externalWidthMm)?Math.max(65,Math.min(300,d.externalWidthMm)):170,externalKeepTogether:d.externalKeepTogether!==false};}
function showWidthCustom(){ $('externalWidthCustom').hidden=$('externalWidthMode').value!=='custom'; }
$('externalWidthMode').onchange=showWidthCustom;
function fillHotkeys(names){names.forEach((name,i)=>{const at=name.lastIndexOf('+');$('hkMod'+i).value=name.slice(0,at);$('hkKey'+i).value=name.slice(at+1);});}
$('resetHotkeys').onclick=()=>{fillHotkeys(defaultHotkeys);$('hotkeyFeedback').textContent='기본값을 선택했습니다. 단축키 적용을 누르세요.';};
$('saveHotkeys').onclick=()=>{
  if(hotkeyPending)return;
  const names=[0,1,2].map(i=>$('hkMod'+i).value+'+'+$('hkKey'+i).value);
  if(new Set(names).size!==3){$('hotkeyFeedback').textContent='같은 단축키를 중복 지정할 수 없습니다.';return;}
  hotkeyPending=true;$('saveHotkeys').disabled=true;$('hotkeyFeedback').textContent='등록 확인 중…';
  send('saveHotkeys',{paragraph:names[0],whole:names[1],clipboard:names[2],externalAutoReview:$('externalAutoReview').checked,externalOutput:$('externalOutput').value,externalSelectionInsert:$('externalSelectionInsert').checked,externalBoxFormat:$('externalBoxFormat').value,externalStyleAuto:$('externalStyleAuto').checked,externalWidthMode:$('externalWidthMode').value,externalWidthMm:Math.max(65,Math.min(300,Math.round(Number($('externalWidthMm').value)||170))),externalKeepTogether:$('externalKeepTogether').checked});
};
const localPresets=[['qwen2.5:3b','경량 · 약 1.9GB'],['qwen2.5:7b','기본 · 약 4.7GB'],['qwen2.5:1.5b','초경량 · 약 1.0GB'],['qwen2.5:0.5b','초경량 · 약 0.4GB'],['qwen2.5:14b','고사양 · 약 9GB'],['qwen2.5:32b','고사양 · 약 20GB'],['qwen2.5:72b','고사양 · 약 47GB']];
let installedLocalModels=[],localListKnown=false,localListPending=false;
function renderLocalModelOptions(){
  const input=$('localModel'),select=$('localModelChoice'),current=input.value||'qwen2.5:7b';
  const list=new Map(localPresets),installed=new Map(installedLocalModels.map(x=>[x.name,x.size]));
  for(const x of installedLocalModels)if(!list.has(x.name))list.set(x.name,'');
  select.replaceChildren();
  const ordered=[...list.entries()].sort((a,b)=>Number(installed.has(b[0]))-Number(installed.has(a[0])));
  for(const [name,desc] of ordered){
    const opt=document.createElement('option');opt.value=name;
    const state=installed.has(name)?'설치됨 · '+(installed.get(name)/1e9).toFixed(1)+'GB':localListKnown?'미설치':'확인 전';
    opt.textContent=name+' — '+state+(desc&&!installed.has(name)?' · '+desc:'');select.append(opt);
  }
  const custom=document.createElement('option');custom.value='__custom__';custom.textContent='직접 입력…';select.append(custom);
  select.value=list.has(current)?current:'__custom__';input.value=current;
  $('customLocalModelWrap').hidden=select.value!=='__custom__';
}
function refreshLocalModels(){
  if(localListPending)return;localListPending=true;
  $('refreshLocalModels').disabled=true;$('localModelListStatus').textContent='Ollama 설치 모델 확인 중…';send('listLocalModels');
}
$('refreshLocalModels').onclick=refreshLocalModels;
$('localModelChoice').onchange=()=>{
  const model=$('localModelChoice').value;
  $('customLocalModelWrap').hidden=model!=='__custom__';
  $('localTestResult').textContent='';
  if(model!=='__custom__')$('localModel').value=model;
  else $('localModel').focus();
};
$('localModel').oninput=()=>{$('localTestResult').textContent='';};
const modeNames={local:'Ollama 로컬 AI',law:'법제처 단독 조회',manual:'ChatGPT 수동 연계',openai:'OpenAI API (유료)'};
function settingsMode(){const m=$('aiMode').value;$('localConfig').hidden=m!=='local';$('openaiConfig').hidden=m!=='openai';$('modeSettingsHint').textContent={local:'PC에서 AI 분석. 법령 검색은 법제처 API를 사용합니다.',law:'AI 분석 없이 지정 법령·조항 또는 공개 키워드로 법령 본문을 조회합니다.',manual:'요청문을 복사한 뒤 ChatGPT 웹에서 직접 분석합니다.',openai:'API 키 및 별도의 사용 요금이 필요합니다.'}[m]||'';}
function savedMode(m){$('modeHint').textContent='AI 모드: '+(modeNames[m]||modeNames.local);$('consentText').textContent={local:'문서에 개인정보·비공개 정보가 없으며 로컬 AI 분석에 동의합니다.',law:'문서에 개인정보·비공개 정보가 없음을 확인합니다.',manual:'개인정보·비공개 정보가 없고 ChatGPT에 수동으로 전송할 수 있는 자료임을 확인합니다.',openai:'개인정보·비공개 정보가 없으며 유료 OpenAI API로 전송하는 데 동의합니다.'}[m]||'';$('consentText').textContent+=' 직접 입력한 공개 법령 검색어의 법제처 조회에 동의합니다.';$('consent').checked=false;}
$('aiMode').onchange=()=>{settingsMode();if($('aiMode').value==='local')refreshLocalModels();};
$('testLocal').onclick=()=>{$('localTestResult').textContent='확인 중…';$('testLocal').disabled=true;send('testLocal',{localModel:$('localModel').value.trim()});};
$('downloadOllama').onclick=()=>send('openOllama');
$('copyRecommended').onclick=()=>send('copy',{text:$('recommendedDraft').textContent});
$('copyProofread').onclick=()=>send('copy',{text:$('proofread').textContent});
$('copyPrompt').onclick=()=>send('copy',{text:$('manualPrompt').value});
$('openChatGPT').onclick=()=>send('openChatGPT');
settingsMode();
function renderSuggestions(list){items=list;active=0;const box=$('suggestions');box.replaceChildren();box.hidden=!items.length;$('command').setAttribute('aria-expanded',String(items.length>0));items.forEach((x,i)=>{const b=document.createElement('button');b.type='button';b.className='suggestion'+(i===0?' active':'');b.setAttribute('role','option');b.textContent=x[0];const d=document.createElement('small');d.textContent=x[1];b.append(d);b.addEventListener('mousedown',e=>e.preventDefault());b.addEventListener('click',()=>choose(i));box.append(b);});}
function choose(i){if(!items[i])return;const item=items[i];$('command').value=item[0];captureOverride=false;rememberMode(item[0]);$('consent').checked=false;renderSuggestions([]);$('command').focus();}
function update(){clearTimeout(lookupTimer);const q=$('command').value;const local=cmds.filter(x=>!q||q==='쳇_'||cmds.some(c=>c[0]===q)||x[0].startsWith(q));renderSuggestions(local);}
$('command').addEventListener('input',()=>{captureOverride=false;const mode=modeFrom($('command').value);if(mode&&mode!==savedReviewCommand)rememberMode(mode);$('consent').checked=false;update();});$('command').addEventListener('focus',update);
$('command').addEventListener('keydown',e=>{if(e.key==='Escape'){renderSuggestions([]);return;}if(!items.length||$('suggestions').hidden)return;if(e.key==='ArrowDown'||e.key==='ArrowUp'){e.preventDefault();active=(active+(e.key==='ArrowDown'?1:-1)+items.length)%items.length;[...$('suggestions').children].forEach((x,i)=>x.classList.toggle('active',i===active));$('suggestions').children[active].scrollIntoView({block:'nearest'});}else if(e.key==='Tab'||e.key==='Enter'&&!e.ctrlKey){e.preventDefault();choose(active);}});
document.addEventListener('click',e=>{if(!e.target.closest('.commandwrap'))renderSuggestions([]);});
document.querySelectorAll('[data-command]').forEach(x=>x.onclick=()=>{$('command').value=x.dataset.command;captureOverride=false;rememberMode(x.dataset.command);$('consent').checked=false;$('command').focus();update();});
$('document').addEventListener('input',()=>{$('consent').checked=false;$('count').textContent=$('document').value.length.toLocaleString()+'자';});
let started=0,elapsedTimer=null;
function tick(){if(started)$('elapsed').textContent=Math.floor((Date.now()-started)/1000)+'초';}
function startProgress(){clearInterval(elapsedTimer);started=Date.now();$('progressBox').hidden=false;$('progressStage').textContent='검증 준비 중';tick();elapsedTimer=setInterval(tick,500);}
function endProgress(){tick();clearInterval(elapsedTimer);elapsedTimer=null;started=0;}
function run(){startProgress();renderSuggestions([]);$('notice').textContent='';$('report').hidden=true;$('empty').hidden=false;$('status').textContent='검증 중';$('status').className='pill neutral';$('manualWrap').hidden=true;$('manualPrompt').value='';const raw=$('command').value.trim()||savedReviewCommand;if(!captureOverride&&modeFrom(raw)&&(modeFrom(raw)!==savedReviewCommand||$('reviewScope').value!==savedReviewScope))rememberMode(modeFrom(raw));const command=$('reviewScope').value==='document'&&!raw.startsWith('쳇전문_')?'쳇전문_'+(raw.startsWith('쳇_')?raw.slice(2):raw):raw;send('review',{command,document:$('document').value,consent:$('consent').checked});}
$('run').onclick=run;$('cancel').onclick=()=>send('cancel');document.addEventListener('keydown',e=>{if(e.ctrlKey&&e.key==='Enter'){e.preventDefault();if(!$('run').disabled&&!$('settingsDialog').open)run();}});
const settingsPanels=['General','Guidelines','Writing','Hotkeys','Diagnostics'];
function selectSettingsTab(name){for(const key of settingsPanels){$('panel'+key).hidden=key!==name;$('tab'+key).setAttribute('aria-pressed',String(key===name));}if(name==='Diagnostics')send('pasteStatus');if(name==='Writing')send('writingStatus');}
for(const key of settingsPanels)$('tab'+key).onclick=()=>selectSettingsTab(key);
$('toggleSettings').onclick=()=>{selectSettingsTab('General');if(lastSettings){for(const id of ['aiMode','localModel','model','jurisdiction','format','allowedApps'])$(id).value=lastSettings.settings[id];for(const id of ['tray','autoStart','externalSuggestions','externalCopyFallback'])$(id).checked=lastSettings.settings[id];}settingsMode();renderLocalModelOptions();if($('aiMode').value==='local')refreshLocalModels();$('defaultCommand').value=savedReviewCommand;$('defaultReviewScope').value=savedReviewScope;fillHotkeys(currentHotkeys);fillExternalOptions();$('guidelineFolder').value=savedGuidelineFolder;$('hotkeyFeedback').textContent='';$('settingsDialog').showModal();};
$('saveSettings').onclick=()=>{const p={};for(const id of ['aiMode','localModel','model','jurisdiction','format','allowedApps','oc','key','defaultCommand','defaultReviewScope'])p[id]=$(id).value;for(const id of ['tray','autoStart','externalSuggestions','externalCopyFallback'])p[id]=$(id).checked;send('settings',p);$('key').value='';$('oc').value='';$('settingsDialog').close();};
$('copy').onclick=()=>send('copy',{text:$('rewrite').textContent});
$('retryHotkeys').onclick=()=>send('retryHotkeys');
$('importClipboard').onclick=()=>send('importClipboard');
$('returnEditor').onclick=()=>send('returnEditor');
$('copyReviewBox').onclick=()=>send('copyReviewBox');
$('copyReviewTextBox').onclick=()=>send('copyReviewTextBox');
$('copyReturn').onclick=()=>send('copyReturn',{text:$('rewrite').textContent});

function renderCorrectionText(id,text,ranges){
  const el=$(id);text=text||'';el.textContent='';
  let pos=0;
  for(const r of ranges||[]){
    if(!Number.isInteger(r.start)||!Number.isInteger(r.length)||r.start<pos||r.length<=0||r.start+r.length>text.length)continue;
    if(r.start>pos)el.append(document.createTextNode(text.slice(pos,r.start)));
    const span=document.createElement('span');span.className='spelling-changed';span.textContent=text.slice(r.start,r.start+r.length);el.append(span);
    pos=r.start+r.length;
  }
  if(pos<text.length)el.append(document.createTextNode(text.slice(pos)));
}
function result(r){$('empty').hidden=true;$('proofreadWrap').hidden=!(r.proofreadStatus||r.proofread||r.proofreadNotes||r.writingReferences);$('proofreadNotes').textContent=r.proofreadNotes||'';$('proofreadNotes').hidden=!r.proofreadNotes;$('writingReferences').textContent=r.writingReferences?'참고자료: '+r.writingReferences:'';$('writingReferences').hidden=!r.writingReferences;$('proofreadStatus').textContent=r.proofreadStatus||'';const duplicateProof=!!r.proofread&&(r.proofread===r.recommendedDraft||(r.recommendedDraft||'').endsWith('\n\n2. '+r.proofread));renderCorrectionText('proofread',duplicateProof?'':r.proofread,duplicateProof?[]:r.proofreadChanges);$('copyProofread').hidden=!r.proofread||duplicateProof;$('recommendedWrap').hidden=!(r.recommendedDraft||r.draftNotice);$('recommendedHeading').textContent=r.draftIsOriginal?'검토용 공문 초안 (원문 유지)':'추천 공문 문안 (표현 정리)';$('copyRecommended').textContent=r.draftIsOriginal?'검토용 초안 복사':'추천 문안 복사';$('draftNotice').textContent=r.draftNotice||'';renderCorrectionText('recommendedDraft',r.recommendedDraft,r.recommendedChanges);$('recommendedDraft').hidden=!r.recommendedDraft;$('copyRecommended').hidden=!r.recommendedDraft;
const guides=r.guidelines||[],groups=r.guidelineGroups||[];$('guideSourcesWrap').hidden=!guides.length;$('guideSourceHeading').textContent='검색한 업무 지침 ('+groups.length+'개 파일 · '+guides.length+'개 발췌)';$('guideSources').replaceChildren();
const byId=new Map(guides.map(g=>[g.id,g]));
for(const group of groups){
  const x=document.createElement('details');x.className='source guideline-file';
  const h=document.createElement('summary');const name=document.createElement('span');name.className='guide-filename';name.textContent=group.displayFile??group.file;h.append(name);
  const refs=document.createElement('small');refs.className='guide-pages';refs.textContent=group.referenceLine;h.append(refs);x.append(h);
  for(const location of group.locations){const section=document.createElement('div');section.className='guide-location';const title=document.createElement('strong');title.textContent=(location.displayLocation??location.location)+' ['+location.ids.join(', ')+']';section.append(title);
    for(const id of location.ids){const g=byId.get(id);if(!g)continue;const label=document.createElement('small');label.className='guide-excerpt';label.textContent=g.id+' · '+g.location.replace(/^PDF (?=\d+쪽)/i,'')+(g.reviewState?' · '+g.reviewState:'');section.append(label);const p=document.createElement('p');p.className='pre';p.textContent=g.text;section.append(p);}x.append(section);}
  const first=group.locations[0]?.ids[0];if(first){const b=document.createElement('button');b.textContent='지침 원본 열기';b.onclick=()=>send('openGuideline',{id:first});x.append(b);}$('guideSources').append(x);
}
$('sourceHeading').hidden=guides.length>0&&!(r.sources||[]).length;$('sources').hidden=$('sourceHeading').hidden;$('candidateWrap').hidden=!r.candidates;$('candidates').textContent=r.candidates||'';$('checkWrap').hidden=!r.checkPoints;$('checkPoints').textContent=r.checkPoints||'';$('sourceHeading').textContent='공식 법령 원문 ('+(r.sources||[]).length+'개)';$('report').hidden=false;$('status').textContent=r.status;$('status').className='pill '+(r.status==='적합'?'':'warn');$('summary').textContent=r.summary;$('warnings').replaceChildren();for(const w of r.displayWarnings||r.warnings||[]){const el=document.createElement('div');el.className='warning';el.textContent=w;$('warnings').append(el);}$('sources').replaceChildren();for(const s of r.sources||[]){const x=document.createElement('details');x.className='source';const h=document.createElement('summary');h.textContent=s.id+' · '+s.label;x.append(h);const p=document.createElement('p');p.className='pre';p.textContent='시행일: '+(s.effective||'확인 필요')+'\n'+s.text;x.append(p);const b=document.createElement('button');b.textContent='공식 원문 열기';b.onclick=()=>send('open',{url:s.url});x.append(b);$('sources').append(x);}$('rewriteWrap').hidden=!r.rewrite;$('rewriteHeading').textContent=r.draftIsOriginal?'검토용 공문 초안 (원문 유지)':'검토용 수정 문안';renderCorrectionText('rewrite',r.rewrite,r.rewriteChanges);$('manualWrap').hidden=!r.manualPrompt;$('manualPrompt').value=r.manualPrompt||'';}
bridge?.addEventListener('message',({data:m})=>{const d=m.data;switch(m.type){
case 'settings':{
const initial=!lastSettings;const changed=savedReviewCommand!==d.settings.defaultCommand||savedReviewScope!==d.settings.defaultReviewScope;
lastSettings=d;savedReviewCommand=modeFrom(d.settings.defaultCommand||'')||'쳇근거_';savedReviewScope=d.settings.defaultReviewScope==='document'?'document':'paragraph';
if(initial||changed){$('command').value=savedReviewCommand;$('reviewScope').value=savedReviewScope;captureOverride=false;}
$('defaultCommand').value=savedReviewCommand;$('defaultReviewScope').value=savedReviewScope;$('writingFolder').value=d.settings.writingReferenceFolder||'';$('proofreadAi').checked=d.settings.proofreadAi!==false;$('userProofreadRules').value=d.settings.userProofreadRules||'';showOcState(d);savedGuidelineFolder=d.settings.guidelineFolder||'';$('guidelineFolder').value=savedGuidelineFolder;readExternalOptions(d.settings);fillExternalOptions();for(const id of ['aiMode','localModel','model','jurisdiction','format','allowedApps'])$(id).value=d.settings[id];for(const id of ['tray','autoStart','externalSuggestions','externalCopyFallback'])$(id).checked=d.settings[id];$('connection').textContent='법령 '+(d.hasOc?'설정됨':'미설정')+' · '+(modeNames[d.settings.aiMode]||modeNames.local)+(d.settings.aiMode==='openai'?(d.hasKey?' · 키 설정됨':' · 키 미설정'):'');savedMode(d.settings.aiMode);settingsMode();renderLocalModelOptions();if(d.settings.aiMode==='local')$('modeHint').textContent+=' · '+d.settings.localModel;break;}
case 'reviewModeSaved':savedReviewCommand=modeFrom(d.command)||'쳇근거_';savedReviewScope=d.scope==='document'?'document':'paragraph';if(lastSettings){lastSettings.settings.defaultCommand=savedReviewCommand;lastSettings.settings.defaultReviewScope=savedReviewScope;}break;
case 'ocState':if(lastSettings){lastSettings.hasOc=d.hasOc;lastSettings.ocSaved=d.ocSaved;lastSettings.ocLoadError=d.ocLoadError;const m=lastSettings.settings.aiMode;$('connection').textContent='법령 '+(d.hasOc?'설정됨':'미설정')+' · '+(modeNames[m]||modeNames.local)+(m==='openai'?(lastSettings.hasKey?' · 키 설정됨':' · 키 미설정'):'');}showOcState(d);break;
case 'writingFolder':$('writingFolder').value=d;$('writingIndexStatus').textContent='선택됨. 저장 및 색인 갱신을 누르세요.';break;
case 'writingFolderSaved':$('writingFolder').value=d;break;
case 'writingIndex':endWriting();$('writingIndexStatus').textContent=formatIndex(d);break;
case 'writingIndexMessage':endWriting();$('writingIndexStatus').textContent=d;break;
case 'proofreadingSaved':$('proofreadingStatus').textContent=d;break;
case 'guidelineFolder':$('guidelineFolder').value=d;$('guidelineIndexStatus').textContent='선택됨. 저장 및 색인 갱신을 누르세요.';break;
case 'guidelineFolderSaved':savedGuidelineFolder=d;$('guidelineFolder').value=d;break;
case 'pasteStatus':$('pasteStatusText').textContent=d.status+' (단계: '+d.stage+')';break;
case 'guidelineIndex':endGuidelineBuild();$('guidelineIndexStatus').textContent=formatIndex(d);break;
case 'guidelineStoredStatus':if(!indexPending)$('guidelineIndexStatus').textContent=formatIndex(d);break;
case 'guidelineStoredError':if(!indexPending)$('guidelineIndexStatus').textContent=d;break;
case 'guidelineIndexError':endGuidelineBuild();$('guidelineIndexStatus').textContent=d;break;
case 'externalOptions':readExternalOptions(d);fillExternalOptions();break;
case 'hotkeySave':hotkeyPending=false;$('saveHotkeys').disabled=false;$('hotkeyFeedback').textContent=d.message;break;
case 'hotkeys':currentHotkeys=d.map(x=>x.key);$('hotkeyStatus').textContent=d.map(x=>x.key+' · '+x.action+' : '+(x.registered?'등록 성공':'등록 실패')).join(' / ');break;
case 'lawApiDiagnosisResult':$('lawApiDiagnosis').disabled=false;$('lawApiDiagnosisResult').textContent=d;break;
case 'reviewDiagnosticsResult':$('reviewDiagnosticsResult').textContent=d;break;
case 'notice':$('notice').textContent=d;break;
case 'busy':$('saveOc').disabled=d;$('clearOc').disabled=d;$('copyReviewBox').disabled=d;$('copyReviewTextBox').disabled=d;$('command').disabled=d;$('document').disabled=d;$('run').disabled=d;$('importClipboard').disabled=d;$('cancel').disabled=!d;$('toggleSettings').disabled=d;if(!d)endProgress();break;
case 'progress':$('progressBox').hidden=false;$('progressStage').textContent=d;break;
case 'localModels':localListPending=false;$('refreshLocalModels').disabled=false;localListKnown=!d.error;installedLocalModels=d.models||[];renderLocalModelOptions();$('localModelListStatus').textContent=d.error||('설치된 로컬 모델 '+installedLocalModels.length+'개 · 선택 후 일반 설정 저장');break;
case 'localTest':$('localTestResult').textContent=d;$('testLocal').disabled=false;break;
case 'cancelled':$('progressStage').textContent='검증 취소';$('status').textContent='취소됨';$('notice').textContent=d;break;
case 'error':$('progressStage').textContent='검증 실패';result({status:'실행 실패',summary:d,sources:[],warnings:[],rewrite:''});$('notice').textContent=d;break;
case 'result':$('progressStage').textContent=d.status==='원문 조회 실패'||d.status==='후보 없음'?'검증 종료 · 확인 필요':'검증 처리 완료';result(d);break;
case 'capture':captureOverride=true;$('report').hidden=true;$('empty').hidden=false;$('progressBox').hidden=true;$('status').textContent='검증 준비';$('status').className='pill neutral';$('rewrite').textContent='';$('manualPrompt').value='';$('notice').textContent='';$('externalInfo').hidden=false;$('externalSource').textContent='외부 프로그램: '+(d.process||'')+' · '+(d.method||'');$('copyReturn').hidden=d.canReturn===false;$('returnEditor').hidden=d.canReturn===false;$('document').value=d.text;$('reviewScope').value=d.command.startsWith('쳇전문_')?'document':'paragraph';$('command').value=d.command.startsWith('쳇전문_쳇')?d.command.slice('쳇전문_'.length):d.command;$('consent').checked=false;$('document').dispatchEvent(new Event('input'));$('command').focus();update();break;
case 'hits':case 'articles':break;
}});send('ready');
