(function(){
'use strict';
const root=[...document.querySelectorAll('[data-ms-issues]')].reverse().find(x=>!x.dataset.ready);
if(!root)return;root.dataset.ready='1';
const $=s=>root.querySelector(s),el=(tag,text,cls)=>{const n=document.createElement(tag);if(text!=null)n.textContent=text;if(cls)n.className=cls;return n};
const states={open:'Ouvert',progress:'En cours',waiting:"En attente d’infos",resolved:'Résolu',rejected:'Rejeté'};
const types={Movie:'Film',Series:'Série',Season:'Saison',Episode:'Épisode',Audio:'Audio',Book:'Livre',AudioBook:'Livre audio',MusicAlbum:'Album',Video:'Vidéo',BoxSet:'Collection',MusicVideo:'Clip musical',Photo:'Photo',PhotoAlbum:'Album photo',Trailer:'Bande-annonce',Playlist:'Liste de lecture',Recording:'Enregistrement',Program:'Programme',TvProgram:'Programme TV',LiveTvProgram:'Programme TV en direct',Folder:'Dossier',CollectionFolder:'Bibliothèque',Person:'Personne',MusicArtist:'Artiste',Global:'Global'};
let admin=false,tab='active',rows=[],mine=[],stats=null,days=12,epoch=0,statsEpoch=0,busy=false,loadedToken=null,mineLoaded=false,listLoaded=false;
const session=supportSession;
const device=()=>{try{return session().deviceId?.()||null}catch{return null}};
const api=(path,method,body,params)=>supportRequest('MediaSupport/issues',path,method,body,params);
const msg=(s,error=false)=>{const n=$('[data-ms-message]');n.textContent=s;n.className=error?'ms-error':''};
const button=(s,fn,cls)=>{const b=el('button',s,cls);b.type='button';b.onclick=fn;return b};
const badge=(s,cls)=>el('span',s,'ms-badge '+(cls||''));
const date=s=>s?new Date(s).toLocaleString('fr-FR'):'Non disponible';
const textValue=v=>v==null||v===''?'Non disponible':String(v);
const mediaTitle=s=>!s?'Signalement global':(s.seriesName?s.seriesName+' · ':'')+s.name+(s.year?' ('+s.year+')':'')+(s.episode!=null?' · Saison '+textValue(s.season)+' - Épisode '+s.episode:s.season!=null?' · Saison '+s.season:'');
const navigate=id=>{location.hash='#/details?id='+encodeURIComponent(id)};
function contextGrid(values){const grid=el('div',null,'ms-context');for(const [k,v] of Object.entries(values)){const cell=el('div');cell.append(el('b',k),el('span',textValue(v)));grid.append(cell)}return grid}
async function mutate(fn,s){if(busy)return;busy=true;msg('Enregistrement…');try{await fn();return await load(s)}catch(e){if(authFailure(e,loadedToken))resetAll();msg(e.message,true);return false}finally{busy=false}}
function relink(issue){
 const box=el('div',null,'ms-panel'),line=el('div',null,'ms-row ms-search'),input=el('input');input.placeholder='Titre ou identifiant Jellyfin';input.setAttribute('aria-label','Rechercher un contenu');const results=el('div');
 const search=async()=>{results.replaceChildren();try{const hits=await api('admin/candidates','GET',undefined,{q:input.value});const filtered=hits.filter(x=>x.kind===issue.original.kind);if(!filtered.length){results.append(el('p','Aucun contenu compatible.'));return}for(const h of filtered){const b=button(mediaTitle(h),()=>{if(confirm('Rattacher ce signalement à ce contenu ?'))mutate(()=>api('admin/'+issue.id+'/link','PUT',{itemId:h.id}),'Signalement rattaché.')});b.style.display='block';b.style.margin='.4rem 0';results.append(b)}}catch(e){results.append(el('p',e.message,'ms-error'))}};
 line.append(input,button('Rechercher',search),button('Annuler',()=>box.remove()));box.append(line,results);return box;
}
function issueCard(r){
 const d=el('details',null,'ms-case'),summary=el('summary'),status=states[r.status]||r.status;summary.append(el('span',r.title+' · '+status),document.createTextNode(' · '+date(r.created)));d.append(summary);
 const body=el('div');const flags=el('div',null,'ms-row');if(r.hidden)flags.append(badge('Masqué'));if(r.missing)flags.append(badge('Contenu absent','ms-warn'));if(r.replacementDetected)flags.append(badge('Nouvelle version détectée','ms-ok'));body.append(flags,el('p',r.explanation,'ms-description'));
 const c=r.context||{};body.append(contextGrid({'Auteur':r.ownerName,'Appareil':c.device,'Client':c.client}));
 if(r.original){const original=el('details');original.append(el('summary','Contenu au moment du signalement'),contextGrid({'Titre':mediaTitle(r.original),'Type':types[r.original.kind]||r.original.kind,'Chemin':r.original.path,'Identifiants':Object.entries(r.original.providers||{}).map(([k,v])=>k+': '+v).join(' · '),'Identifiants série':Object.entries(r.original.seriesProviders||{}).map(([k,v])=>k+': '+v).join(' · '),'ID Jellyfin':r.original.id}));body.append(original)}
 if(r.linked&&r.original&&r.linked.id!==r.original.id)body.append(contextGrid({'Contenu rattaché':mediaTitle(r.linked),'Nouveau chemin':r.linked.path}));
 const actions=el('div',null,'ms-row'),sel=el('select');sel.setAttribute('aria-label','Statut du signalement');for(const [k,v] of Object.entries(states)){const o=el('option',v);o.value=k;sel.append(o)}sel.value=r.status;sel.onchange=async()=>{if(busy){sel.value=r.status;return}const value=sel.value;sel.disabled=true;const ok=await mutate(()=>api('admin/'+r.id+'/status','PUT',{status:value}),'Statut mis à jour.');if(!ok)sel.value=r.status;sel.disabled=false};
 actions.append(sel,button(r.hidden?'Réafficher':'Masquer',()=>mutate(()=>api('admin/'+r.id+'/hidden','PUT',{hidden:!r.hidden}),'Visibilité modifiée.')));
 if(r.linked&&!r.missing)actions.append(button('Ouvrir la fiche',()=>navigate(r.linked.id)));
 if(r.original)actions.append(button('Rattacher à un contenu',()=>{if(!body.querySelector('.ms-search'))body.append(relink(r))}));
 actions.append(button('Supprimer',()=>{if(confirm('Supprimer définitivement ce signalement ?'))mutate(()=>api('admin/'+r.id,'DELETE'),'Signalement supprimé.')}));
 body.append(actions);d.append(body);return d;
}
const openAdmin=new Set(),openMine=new Set();
function existingCards(list,opened){const old=new Map();for(const n of list.querySelectorAll('[data-ms-card-id]')){old.set(n.dataset.msCardId,n);if(n.open)opened.add(n.dataset.msCardId);else opened.delete(n.dataset.msCardId)}return old}
function stableCard(r,old,opened,create){
 const signature=JSON.stringify(r),previous=old.get(r.id);
 if(previous&&previous.dataset.msSignature===signature)return previous;
 const card=create(r);card.dataset.msCardId=r.id;card.dataset.msSignature=signature;card.open=opened.has(r.id);
 const oldDetails=previous?.querySelector('details');const newDetails=card.querySelector('details');if(oldDetails&&newDetails)newDetails.open=oldDetails.open;
 return card;
}
function drawList(){
 const list=$('[data-ms-list]'),old=existingCards(list,openAdmin);const groups=new Map();
 for(const r of rows.filter(r=>tab==='history'?['resolved','rejected'].includes(r.status):!['resolved','rejected'].includes(r.status))){
  const key=r.linked?.id||'global';if(!groups.has(key))groups.set(key,[]);groups.get(key).push(r);
 }
 if(!groups.size){const text=!listLoaded?'Chargement des signalements…':tab==='history'?'Aucun signalement dans l’historique.':'Aucun signalement à traiter.';if(list.textContent!==text)list.replaceChildren(el('p',text,'ms-muted'));return}
 const priorGroups=new Map([...list.querySelectorAll('[data-ms-group]')].map(n=>[n.dataset.msGroup,n]));
 const next=[];
 for(const [key,issues] of groups){
  let box=priorGroups.get(key);
  if(!box){box=el('section',null,'ms-group');box.dataset.msGroup=key;box.append(el('h2'),el('div',null,'ms-muted'))}
  box.children[0].textContent=mediaTitle(issues[0].linked);box.children[1].textContent=issues.length+' signalement(s)';
  const cards=issues.map(r=>stableCard(r,old,openAdmin,issueCard));
  // Patch only changed cards; avoid detaching unrelated open cards and their inputs.
  for(let i=0;i<cards.length;i++){const existing=box.children[i+2];if(existing!==cards[i])box.insertBefore(cards[i],existing||null)}
  while(box.children.length>cards.length+2)box.lastElementChild.remove();
  next.push(box);
 }
 for(let i=0;i<next.length;i++){const existing=list.children[i];if(existing!==next[i])list.insertBefore(next[i],existing||null)}
 while(list.children.length>next.length)list.lastElementChild.remove();
}
function drawStats(){
 const target=$('[data-ms-stats]');target.replaceChildren();if(!stats){target.append(el('p','Chargement des statistiques…','ms-muted'));return;}
 const grid=el('div',null,'ms-grid');for(const [k,v] of [['Total',stats.total],...Object.entries(states).map(([k,v])=>[v,stats.statuses[k]||0]),['Masqués',stats.hidden],['Contenus absents',stats.missing]]){const b=el('div',null,'ms-panel ms-metric');b.append(el('span',k,'ms-muted'),el('strong',v));grid.append(b)}target.append(grid);
 const detail=el('div',null,'ms-grid ms-detail');for(const [label,values,format] of [['Par type de média',stats.byType,i=>types[i.name]||i.name],['Par utilisateur',stats.byUser,i=>i.name],['Évolution sur six mois',stats.byMonth,i=>i.month.split('-').reverse().join('/')],['Contenus les plus signalés',stats.top,i=>i.name]]){
  const panel=el('section',null,'ms-panel');panel.append(el('h2',label));const max=Math.max(1,...values.map(x=>x.count));if(!values.length)panel.append(el('p','Aucune donnée','ms-muted'));for(const i of values){const row=el('div',null,'ms-row'),name=el('span',format(i)),count=el('strong',i.count),bar=el('div',null,'ms-bar'),fill=el('div');name.style.flex='1';fill.style.width=100*i.count/max+'%';row.append(name,count);bar.append(fill);panel.append(row,bar)}detail.append(panel);
 }target.append(detail);
}
function ownCard(r){
 const box=el('details',null,'ms-case'),summary=el('summary');
 summary.append(el('span',r.title+' · '+mediaTitle(r.linked||r.original)+' · '+(states[r.status]||r.status)),document.createTextNode(' · '+date(r.created)));box.append(summary);
 const body=el('div'),target=el('p',mediaTitle(r.linked||r.original),'ms-muted');body.append(target);
 if(r.unavailable)body.append(badge('Contenu indisponible','ms-warn'));
 const explanation=el('p',r.explanation,'ms-description'),actions=el('div',null,'ms-row');body.append(explanation,actions);
 const edit=button('Modifier',()=>{
  if(body.querySelector('[data-ms-own-edit]'))return;
  const form=el('form');form.dataset.msOwnEdit='1';
  const field=(labelText,control)=>{const label=el('label',labelText,'ms-field');label.append(control);return label};
  const title=el('input');title.name='title';title.required=true;title.maxLength=150;title.value=r.title;
  const text=el('textarea');text.name='explanation';text.required=true;text.maxLength=4000;text.value=r.explanation;
  const controls=el('div',null,'ms-row'),save=el('button','Enregistrer','ms-primary');save.type='submit';
  controls.append(save,button('Annuler',()=>{form.remove();explanation.hidden=false;actions.hidden=false}));
  form.append(field('Titre',title),field('Explication',text),controls);
  form.onsubmit=async e=>{e.preventDefault();if(busy)return;save.disabled=true;const ok=await mutate(()=>api('mine/'+r.id,'PUT',{title:title.value,explanation:text.value}),'Signalement modifié.');if(ok&&form.isConnected){form.remove();explanation.hidden=false;actions.hidden=false}save.disabled=false};
  explanation.hidden=true;actions.hidden=true;body.append(form);title.focus();
 });
 actions.append(edit,button('Supprimer',()=>{if(confirm('Supprimer définitivement ce signalement ?'))mutate(()=>api('mine/'+r.id,'DELETE'),'Signalement supprimé.')}));
 if(r.linkedId)actions.append(button('Ouvrir la fiche',()=>navigate(r.linkedId)));
 box.append(body);return box;
}
function drawMine(){
 const list=$('[data-ms-mine-list]'),old=existingCards(list,openMine);
 if(!mine.length){list.replaceChildren(el('p',mineLoaded?'Vous n’avez envoyé aucun signalement.':'Chargement de vos signalements…','ms-muted'));return}
 const cards=mine.map(r=>stableCard(r,old,openMine,ownCard));for(let i=0;i<cards.length;i++){const old=list.children[i];if(old!==cards[i])list.insertBefore(cards[i],old||null)}while(list.children.length>cards.length)list.lastElementChild.remove();
}
function drawTab(){
 $('[data-ms-mine]').hidden=!mineLoaded;$('[data-ms-admin]').hidden=!admin;root.querySelectorAll('[data-ms-tab]').forEach(x=>x.setAttribute('aria-selected',String(x.dataset.msTab===tab)));
 $('[data-ms-list]').hidden=!admin||!['active','history'].includes(tab);$('[data-ms-controls]').hidden=!admin||!['active','history'].includes(tab);
 $('[data-ms-settings]').hidden=!admin||tab!=='settings';$('[data-ms-stats]').hidden=!admin||tab!=='stats';
 if(admin){if(tab==='active'||tab==='history')drawList();if(tab==='stats')drawStats()}
}
function resetPrivate(){admin=false;rows=[];stats=null;listLoaded=false;statsEpoch++;openAdmin.clear();$('[data-ms-list]').replaceChildren();$('[data-ms-stats]').replaceChildren();tab='active';drawTab()}
function resetAll(){mine=[];mineLoaded=false;openMine.clear();$('[data-ms-mine-list]').replaceChildren();resetPrivate()}
function authFailure(e,token){return window.ApiClient?.accessToken?.()!==token||[401,403].includes(e.status)}
function currentToken(){const token=window.ApiClient?.accessToken?.()||null;if(token!==loadedToken){loadedToken=token;resetAll()}return token}
async function loadStats(){
 const token=currentToken(),current=++statsEpoch;if(!admin||!token)return;
 msg('Actualisation des statistiques…');try{const data=await api('admin/statistics');if(current!==statsEpoch)return;stats=data;if(tab==='stats')drawStats();msg('')}
 catch(e){if(current!==statsEpoch)return;if(authFailure(e,token)){if(e.status===403)resetPrivate();else resetAll()}msg(e.message,true)}
}
async function load(message){
 const token=currentToken(),current=++epoch;statsEpoch++;msg('Actualisation…');
 try{
  // Resolve permissions first; never display private data for a different session.
  const [role,own]=await Promise.all([api('role').then(r=>{if(current===epoch&&!r.admin)resetPrivate();return r}),api('mine')]);if(current!==epoch)return;
  mine=own;mineLoaded=true;drawMine();
  if(!role.admin){resetPrivate();drawTab();msg(message||'');return true}
  admin=true;drawTab();
  const jobs=[api('admin/list').then(data=>{if(current!==epoch)return;rows=data.issues;listLoaded=true;days=data.resolvedDays;$('[data-ms-days]').value=days;if(['active','history'].includes(tab))drawList()})];
  if(tab==='stats')jobs.push(api('admin/statistics').then(data=>{if(current!==epoch)return;stats=data;if(tab==='stats')drawStats()}));
  const results=await Promise.allSettled(jobs);if(current!==epoch)return false;
  const error=results.find(x=>x.status==='rejected');
  if(error){if(authFailure(error.reason,token)){if(error.reason.status===403)resetPrivate();else resetAll()}msg(error.reason.message,true);return false}
  msg(message||'');return true;
 }catch(e){if(current===epoch){if(authFailure(e,token))resetAll();msg(e.message,true)}return false}
}
$('[data-ms-new]').onclick=()=>{$('[data-ms-form]').hidden=false;$('[data-ms-entry]').elements.title.focus()};
$('[data-ms-cancel]').onclick=()=>{$('[data-ms-form]').hidden=true;$('[data-ms-entry]').reset()};
$('[data-ms-entry]').onsubmit=async e=>{e.preventDefault();if(busy)return;busy=true;const f=e.currentTarget;try{await api('','POST',{title:f.elements.title.value,explanation:f.elements.explanation.value,itemId:null,deviceId:device()});f.reset();$('[data-ms-form]').hidden=true;await load('Signalement envoyé.')}catch(err){msg(err.message,true)}finally{busy=false}};
root.querySelectorAll('[data-ms-tab]').forEach(x=>x.onclick=()=>{currentToken();if(!admin)return;tab=x.dataset.msTab;statsEpoch++;drawTab();if(tab==='stats')loadStats();else if(!busy)msg('')});$('[data-ms-refresh]').onclick=()=>load();$('[data-ms-mine-refresh]').onclick=()=>load();
$('[data-ms-reconcile]').onclick=()=>mutate(()=>api('admin/reconcile','POST'),'Vérification terminée.');
$('[data-ms-save]').onclick=()=>mutate(()=>api('admin/settings','PUT',{days:Number($('[data-ms-days]').value)}),'Configuration enregistrée.');
load();
})();
