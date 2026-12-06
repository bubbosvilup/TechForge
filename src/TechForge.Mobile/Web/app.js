'use strict';
const $=id=>document.getElementById(id);
let session=null,current=null,source=null,csrf='',review=null,pendingMessage=null,pendingCase=null,pendingUpload=null,refreshing=false,refreshAgain=false,poll=null,latestTrigger=null,uploadAbort=null;
const selectedImages=new Set();
function applyCapturePresentation(){const capture=location.pathname.startsWith('/capture')||session?.profile===2;document.body.classList.toggle('capture',capture);if(capture&&window.matchMedia('(max-width:800px)').matches)$('technician-controls').open=false;$('brand-subtitle').textContent=capture?'CHAT E FOTO / IL TUO LABORATORIO':'HUB / CONVERSAZIONI TECNICHE';document.title=capture?'TechForge · Chat e foto':'TechForge · Hub';}
applyCapturePresentation();
function notice(text){$('notice').textContent=text||'';}
async function api(path,body,options={}){
 const headers={'X-TechForge-CSRF':csrf,...options.headers};
 if(body!==undefined&&!(body instanceof File)){headers['Content-Type']='application/json';body=JSON.stringify(body);}
 const response=await fetch('/api'+path,{method:body===undefined?'GET':'POST',credentials:'same-origin',cache:'no-store',...options,headers,body});
 if(!response.ok){let msg='Connessione non riuscita ('+response.status+').';try{msg=(await response.json()).error||msg;}catch{}
 if(response.status===401){reset();}throw Error(msg);}
 return response.status===204?null:response.json();
}
function reset(){source?.close();source=null;uploadAbort?.abort();clearTimeout(poll);session=null;current=null;csrf='';review=null;pendingMessage=null;pendingCase=null;pendingUpload=null;selectedImages.clear();$('case-select').replaceChildren(new Option('Seleziona conversazione',''));$('case-title').value='';$('device-name').value='';$('case-heading').textContent='Seleziona una lavorazione';$('case-reference').textContent='CONVERSAZIONE CONDIVISA';for(const id of ['session-label','request-status','review-info','review-instructions'])$(id).textContent='';$('photo').value='';$('camera').value='';$('review').close();$('workspace').hidden=true;$('pairing').hidden=false;for(const id of ['history','attachments','memory','stream-text','review-images','review-evidence','review-user','message']){const el=$(id);if(el instanceof HTMLTextAreaElement)el.value='';else el.replaceChildren();}$('connection').textContent='Dispositivo disconnesso';}
async function checkSession(){
 try{session=await api('/session');csrf=session.csrf;if(!session.approved){$('pair-status').textContent='Richiesta inviata. Approva su Hub il dispositivo: '+session.name;$('pairing').hidden=false;$('workspace').hidden=true;poll=setTimeout(checkSession,1500);return;}
 $('pairing').hidden=true;$('workspace').hidden=false;applyCapturePresentation();$('technician-controls').hidden=![0,2].includes(session.profile);
 $('session-label').textContent=session.name+' · '+(session.profile===2?'Telefono · chat e foto':session.profile===0?'Tecnico':'Una sola lavorazione')+' · scade '+new Date(session.expiresAt).toLocaleString('it-IT');$('connection').textContent='Autorizzato su Hub';
 if([0,2].includes(session.profile))await loadCases();else await openCase(session.caseId);
 }catch(e){if(session)notice(e.message);}
}
$('pair-form').addEventListener('submit',async e=>{e.preventDefault();try{await api('/pair',{code:$('pair-code').value,name:$('device-name').value.trim()});$('pair-code').value='';await checkSession();}catch(err){$('pair-status').textContent=err.message;}});
$('disconnect').addEventListener('click',async()=>{try{await api('/disconnect',{});reset();notice('Dispositivo disconnesso. I dati restano su Hub.');}catch(e){notice(e.message);}});
async function loadCases(){const items=await api('/cases');const select=$('case-select');const previous=current?.id;select.replaceChildren(new Option('Seleziona conversazione',''));for(const item of items)select.add(new Option(item.reference+' · '+item.title,item.id));if(previous)select.value=previous;}
$('refresh').addEventListener('click',()=>loadCases().catch(e=>notice(e.message)));
$('case-select').addEventListener('change',()=>{if($('case-select').value)openCase($('case-select').value).catch(e=>notice(e.message));});
$('create-form').addEventListener('submit',async e=>{e.preventDefault();try{pendingCase??={submissionId:crypto.randomUUID(),title:$('case-title').value.trim()};const item=await api('/cases',pendingCase);pendingCase=null;$('case-title').value='';await loadCases();await openCase(item.id);$('photo').focus();notice('Conversazione creata. Puoi fotografare un ordine o aggiungere una nota.');}catch(err){notice(err.message);}});
async function openCase(id){
 if(current?.id!==id&&$('message').value.trim()){notice('Salva la bozza prima di cambiare conversazione.');if([0,2].includes(session.profile))$('case-select').value=current?.id||'';return;}
 source?.close();selectedImages.clear();current=await api('/cases/'+id);if([0,2].includes(session.profile))$('case-select').value=id;renderCase();
 source=new EventSource('/api/events?caseId='+encodeURIComponent(id));
 source.onmessage=event=>{const value=JSON.parse(event.data);if(value.caseId!==current?.id)return;if(value.type==='progress'&&value.progress){current.running=value.progress.stage!=='Richiesta terminata';$('cancel').disabled=!current.running;$('request-status').textContent=value.progress.stage;$('stream').hidden=!value.progress.text;$('stream-text').textContent=value.progress.text;}
 if(value.type==='status'&&value.progress){$('request-status').textContent=value.progress.stage;notice(value.progress.stage);}
 if(value.type==='changed'||value.type==='ready')reloadCase().catch(e=>notice(e.message));$('connection').textContent='Connesso · aggiornamenti attivi';};
 source.addEventListener('revoked',()=>{reset();notice('Sessione revocata o scaduta. Nessun accesso ulteriore consentito.');});
 source.onerror=async()=>{$('connection').textContent='Connessione interrotta · riconnessione automatica';try{await api('/session');}catch(e){notice(e.message);}};
}
async function reloadCase(){if(!current)return;if(refreshing){refreshAgain=true;return;}refreshing=true;const id=current.id;try{const item=await api('/cases/'+id);if(current?.id===id&&item.revision>=current.revision){current=item;renderCase();}}finally{refreshing=false;if(refreshAgain){refreshAgain=false;await reloadCase();}}}
function element(tag,text,cls){const node=document.createElement(tag);if(text!==undefined)node.textContent=text;if(cls)node.className=cls;return node;}
function renderText(parent,text){const parts=text.split('```');for(let i=0;i<parts.length;i++){if(i%2===0)parent.append(element('div',parts[i],'message-text'));else{const code=parts[i].replace(/^[^\r\n]*\r?\n/,'');const pre=element('pre');pre.append(element('code',code));const copy=element('button','Copia codice','secondary');copy.type='button';copy.addEventListener('click',async()=>{try{await navigator.clipboard.writeText(code);copy.textContent='Copiato';}catch{notice('Seleziona e copia il codice. Il browser non consente gli appunti.');}});parent.append(pre,copy);}}}
function imageCard(a,selection=false){const card=element('div',undefined,'photo');const img=element('img');img.src='/api/cases/'+current.id+'/attachments/'+a.id;img.alt=a.originalName;img.loading='lazy';card.append(img,element('p',a.originalName,'muted'));if(selection){const label=element('label');const checkbox=document.createElement('input');checkbox.type='checkbox';checkbox.checked=selectedImages.has(a.id);checkbox.addEventListener('change',()=>checkbox.checked?selectedImages.add(a.id):selectedImages.delete(a.id));label.append(checkbox,document.createTextNode(' Includi nella prossima richiesta AI'));card.append(label);}return card;}
function renderCase(){
 $('case-heading').textContent=current.title;$('case-reference').textContent=current.reference+' · STORIA SU HUB';$('history').replaceChildren();latestTrigger=null;
 for(const message of current.messages){const article=element('article',undefined,message.role===1?'assistant':'technician');article.append(element('div',(message.kind===2?(message.role===1?'ASSISTENTE IMPORTATO':message.role===0?'UTENTE IMPORTATO':'DOCUMENTO IMPORTATO'):message.role===1?'ASSISTENTE':message.role===2?(message.contentType===5?'OSSERVAZIONE DEL DISPOSITIVO':'SISTEMA'):'TECNICO')+' · #'+message.sequence+(message.completion!==0?' · RISPOSTA PARZIALE / FALLITA':''),'eyebrow'));renderText(article,message.content);$('history').append(article);if(message.role===0&&message.kind!==2)latestTrigger=message.id;}
 $('attachments').replaceChildren();for(const a of current.attachments)$('attachments').append(imageCard(a,true));
 $('memory').replaceChildren();for(const m of current.memory){const item=element('p',m.value);item.append(element('small',' · proposta/evidenza: '+m.evidence+' · revisione: '+m.state+' · fonti: '+m.sourceMessageIds.join(', '),'muted'));$('memory').append(item);}
 if(!current.running){$('stream').hidden=true;$('stream-text').textContent='';}
 for(const id of ['save-message','ask','retry','photo','camera'])$(id).disabled=current.isArchived;$('cancel').disabled=!current.running;
}
async function saveMessage(){if(!current)throw Error('Seleziona una conversazione.');const text=$('message').value.trim();if(!text)return latestTrigger;
 if(pendingMessage&&pendingMessage.text!==text)throw Error('Invio precedente incerto: riprova con la stessa bozza prima di modificarla.');pendingMessage??={submissionId:crypto.randomUUID(),text};
 const result=await api('/cases/'+current.id+'/messages',pendingMessage);pendingMessage=null;$('message').value='';latestTrigger=result.id;await reloadCase();return result.id;
}
$('message-form').addEventListener('submit',async e=>{e.preventDefault();try{await saveMessage();notice('Messaggio ricevuto e salvato su Hub.');}catch(err){notice(err.message);}});
async function uploadPhoto(file){if(!file)return;const caseId=current?.id;
 try{if(!current)throw Error('Seleziona una conversazione.');if(!['image/png','image/jpeg'].includes(file.type)||!(/\.(png|jpe?g)$/i).test(file.name)||file.size>25*1024*1024)throw Error('Formato non supportato o dimensione oltre 25 MB. Usa un originale PNG/JPEG.');
 if(uploadAbort)throw Error('Un caricamento e gia attivo.');
 if(pendingUpload&&(pendingUpload.caseId!==caseId||pendingUpload.file.name!==file.name||pendingUpload.file.size!==file.size||pendingUpload.file.lastModified!==file.lastModified))throw Error('Upload precedente incerto: riprova prima con lo stesso file/caso.');
 pendingUpload??={id:crypto.randomUUID(),file,caseId};uploadAbort=new AbortController();$('cancel-upload').disabled=false;$('request-status').textContent='Invio fotografia a Hub...';
 await api('/cases/'+caseId+'/attachments',file,{signal:uploadAbort.signal,headers:{'Content-Type':file.type,'X-File-Name':encodeURIComponent(file.name),'X-Submission-Id':pendingUpload.id}});
 pendingUpload=null;$('photo').value='';$('camera').value='';if(current?.id===caseId)await reloadCase();notice('Fotografia ricevuta da Hub. Nessun invio automatico all AI.');$('request-status').textContent='Fotografia salvata';
 }catch(e){notice(e.name==='AbortError'?'Caricamento annullato. Se la conferma era incerta, riprova lo stesso invio per evitare duplicati.':e.message);}
 finally{uploadAbort=null;$('cancel-upload').disabled=true;$('retry-upload').hidden=!pendingUpload;}
}
for(const id of ['photo','camera'])$(id).addEventListener('change',e=>uploadPhoto(e.target.files[0]));
$('cancel-upload').addEventListener('click',()=>uploadAbort?.abort());
$('retry-upload').addEventListener('click',()=>{if(pendingUpload)uploadPhoto(pendingUpload.file);});
async function prepare(retry){if(!current)throw Error('Seleziona una conversazione.');
 let trigger;
 if(retry){trigger=current.retryTriggerId;if(!trigger)throw Error('Nessuna richiesta fallita da riprovare.');}
 else{trigger=await saveMessage();if(!trigger&&selectedImages.size){$('message').value='Analizza le immagini selezionate e suggerisci la prossima azione utile.';trigger=await saveMessage();}}
 if(!trigger)throw Error('Scrivi una domanda o seleziona una foto.');
 review=await api('/cases/'+current.id+'/ai/prepare',{triggerId:trigger,images:[...selectedImages],retry});
 if(current?.id!==review.caseId){review=null;throw Error('Caso cambiato: preparare di nuovo la richiesta.');}
 $('review-info').textContent=review.provider+' / '+review.model+' · Memoria: '+review.memoryModel+'\n'+review.prices+'\nScade '+new Date(review.expiresAt).toLocaleTimeString();$('review-evidence').value=review.evidenceText;$('review-user').value=review.userText;$('review-instructions').textContent=review.instructions;$('review-images').replaceChildren();for(const id of review.images){const a=current.attachments.find(a=>a.id===id);if(a)$('review-images').append(imageCard(a));}$('images-approved').checked=false;$('review-error').textContent='';$('approve').disabled=false;$('review').showModal();
}
$('ask').addEventListener('click',()=>prepare(false).catch(e=>notice(e.message)));$('retry').addEventListener('click',()=>prepare(true).catch(e=>notice(e.message)));
$('close-review').addEventListener('click',()=>{$('review').close();review=null;});
$('review-form').addEventListener('submit',async e=>{e.preventDefault();if(!review)return;$('approve').disabled=true;try{await api('/cases/'+review.caseId+'/ai/approve',{reviewId:review.reviewId,evidenceText:$('review-evidence').value,userText:$('review-user').value,imagesApproved:$('images-approved').checked});$('review').close();review=null;selectedImages.clear();for(const box of $('attachments').querySelectorAll('input[type=checkbox]'))box.checked=false;current.running=true;$('cancel').disabled=false;notice('Richiesta approvata. Il laboratorio esegue l’AI e salva la risposta.');}catch(err){$('review-error').textContent=err.message;$('approve').disabled=false;}});
$('cancel').addEventListener('click',async()=>{if(current)try{await api('/cases/'+current.id+'/ai/cancel',{});notice('Annullamento richiesto; eventuale risposta parziale sara conservata.');}catch(e){notice(e.message);}});
window.addEventListener('pagehide',()=>{source?.close();});
if(location.hash.startsWith('#pair=')){$('pair-code').value=decodeURIComponent(location.hash.slice(6));history.replaceState(null,'','/');}
checkSession();
