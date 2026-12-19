(function(){
'use strict';
const root=[...document.querySelectorAll('[data-cr-board]')].reverse().find(e=>!e.dataset.crReady);
if(!root)return;root.dataset.crReady='1';
const $=s=>root.querySelector(s), form=$('[data-entry]'), controls=form.elements;
const statusLabels={pending:'En attente',accepted:'Acceptée',refused:'Refusée',available:'Disponible'};
let categories=[],items=[],adminItems=new Map(),isAdmin=false,tmdbConfigured=false,imdbConfigured=false,stats=null,tab='active',editId=null,posterPath=null,imdbPosterUrl=null,loadEpoch=0,loadingEpoch=0,statsEpoch=0,searchEpoch=0,busy=false,loadedToken=null;
const el=(tag,text,cls)=>{const n=document.createElement(tag);if(text!=null)n.textContent=text;if(cls)n.className=cls;return n};
const button=(text,fn,cls='cr-button')=>{const n=el('button',text,cls);n.type='button';n.onclick=fn;return n};
const opt=(value,text)=>{const o=el('option',text);o.value=value;return o};
const msg=(text,error=false,target=$('[data-message]'))=>{target.textContent=text;target.dataset.error=String(error)};
const formMsg=(text,error=false)=>msg(text,error,$('[data-form-message]'));
const norm=x=>String(x||'').normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase();
const session=supportSession;
const request=(path,method,body,params)=>supportRequest('ContentRequests',path,method,body,params);
function validImdbPoster(url){
 try{const u=new URL(url);return u.protocol==='https:'&&!u.port&&!u.username&&!u.password&&!u.search&&!u.hash&&['m.media-amazon.com','ia.media-imdb.com','images-na.ssl-images-amazon.com'].includes(u.hostname)&&/^\/[A-Za-z0-9_./%+@-]+\.(jpg|jpeg|png|webp)$/i.test(u.pathname)}catch{return false}
}
function libraryPoster(ids,title,path=null,imdbUrl=null){
 const [id,...rest]=(Array.isArray(ids)?ids:[]).filter(x=>typeof x==='string'&&/^(?:[a-f0-9]{32}|[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12})$/i.test(x));
 if(!id)return poster(path,title,imdbUrl);
 try{
  const a=session(),im=el('img',null,'cr-poster');im.alt='Affiche de '+title;im.loading='lazy';
  im.onerror=()=>im.replaceWith(libraryPoster(rest,title,path,imdbUrl));
  im.src=typeof a.getImageUrl==='function'?a.getImageUrl(id,{type:'Primary',maxWidth:185,quality:90}):a.getUrl('Items/'+id+'/Images/Primary',{maxWidth:185,quality:90});
  return im;
 }catch{return libraryPoster(rest,title,path,imdbUrl)}
}
function poster(path,title,imdbUrl){
 if(typeof path==='string'&&/^\/[A-Za-z0-9_-]{1,120}\.(jpg|jpeg|png|webp)$/i.test(path)){
  const im=el('img',null,'cr-poster');im.src='https://image.tmdb.org/t/p/w185'+path;im.alt='Affiche de '+title;im.loading='lazy';im.referrerPolicy='no-referrer';im.onerror=()=>im.replaceWith(poster(null,title,imdbUrl));return im;
 }
 if(validImdbPoster(imdbUrl)){const im=el('img',null,'cr-poster');im.src=imdbUrl;im.alt='Affiche de '+title;im.loading='lazy';im.referrerPolicy='no-referrer';im.onerror=()=>im.replaceWith(poster(null,title));return im}
 const n=el('div',null,'cr-poster');const i=el('span','movie','material-icons');i.setAttribute('aria-hidden','true');n.append(i);return n;
}
function categoryOptions(selected){
 controls.categoryId.replaceChildren(...categories.filter(c=>c.enabled||c.id===selected).map(c=>opt(c.id,c.name+(c.enabled?'':' (désactivée)'))));
 if(selected)controls.categoryId.value=selected;
 categoryChanged(false);
}
function categoryChanged(reset){
 const cat=categories.find(c=>c.id===controls.categoryId.value),mode=cat?.tmdbMode||'none';
 $('[data-lookup]').hidden=mode==='none';
 $('[data-search]').disabled=!imdbConfigured&&!tmdbConfigured;
 $('[data-tmdb-id]').hidden=mode==='none';
 $('[data-tmdb-kind]').hidden=mode!=='both';
 if(mode==='movie'||mode==='tv') controls.tmdbKind.value=mode;
 if(reset){posterPath=null;imdbPosterUrl=null;controls.tmdbId.value='';controls.imdbId.value='';$('[data-results]').replaceChildren();searchEpoch++}
}
function openForm(id){
 const row=items.find(r=>r.id===id);if(row&&["audio","subtitle"].includes(row.requestType)){const c=adminItems.get(id)?.content||row.edit;openLanguage(c?.itemId,id,row.requestType,row.trackLanguage);return}
 closeLanguage();
 editId=id||null;form.reset();posterPath=null;imdbPosterUrl=null;formMsg('');$('[data-results]').replaceChildren();searchEpoch++;
 const item=items.find(r=>r.id===id),data=isAdmin?adminItems.get(id)?.content||item?.edit:item?.edit;
 if(id&&!data){msg('Demande non modifiable.',true);return}
 categoryOptions(data?.categoryId);
 if(data){controls.title.value=data.title;controls.year.value=data.year;controls.imdbId.value=data.imdbId||'';controls.tmdbId.value=data.tmdbId||'';controls.tmdbKind.value=data.tmdbKind||controls.tmdbKind.value;posterPath=data.posterPath||null;imdbPosterUrl=data.imdbPosterUrl||null;}
 $('[data-form-title]').textContent=id?'Modifier la demande':'Nouvelle demande';
 $('[data-submit]').textContent=id?'Enregistrer':'Envoyer la demande';
 $('[data-form]').hidden=false;form.scrollIntoView({behavior:'smooth',block:'start'});controls.title.focus();
}
function closeForm(){editId=null;posterPath=null;imdbPosterUrl=null;searchEpoch++;$('[data-form]').hidden=true;$('[data-results]').replaceChildren();form.reset();formMsg('')}
controls.categoryId.onchange=()=>categoryChanged(true);
controls.tmdbId.oninput=()=>{posterPath=null};
controls.imdbId.oninput=()=>{imdbPosterUrl=null};
controls.tmdbKind.onchange=()=>{posterPath=null};
$('[data-new]').onclick=()=>openForm(null);
$('[data-cancel]').onclick=closeForm;
async function search(){
 const term=$('[data-query]').value.trim(),epoch=++searchEpoch;
 if(!term){formMsg('Saisissez un titre ou un identifiant.',true);return}
 const cat=controls.categoryId.value;const result=$('[data-results]');result.replaceChildren();
 $('[data-search]').disabled=true;formMsg('Recherche…');
 try{
  const found=await request('search','GET',undefined,{category:cat,q:term,source:"auto"});
  if(epoch!==searchEpoch||controls.categoryId.value!==cat)return;
  formMsg(found.length?'Sélectionnez le résultat souhaité.':'Aucun résultat. Vous pouvez saisir la demande manuellement.');
  found.forEach(hit=>{
   const b=button(null,()=>{
    controls.title.value=hit.title;controls.year.value=hit.year||'';controls.imdbId.value=hit.imdbId||'';controls.tmdbId.value=hit.tmdbId||'';controls.tmdbKind.value=hit.tmdbKind;posterPath=hit.posterPath;imdbPosterUrl=hit.imdbPosterUrl||null;
    result.replaceChildren();formMsg('Informations récupérées. Vérifiez le titre et l’année.');
   },'cr-button cr-result');
   const copy=el('div');copy.append(el('strong',hit.title),el('div',(hit.year||'Année inconnue')+' · '+(hit.tmdbKind==='tv'?'Série':'Film'),'cr-muted'));b.append(poster(hit.posterPath,hit.title,hit.imdbPosterUrl),copy);result.append(b);
  });
 }catch(e){if(epoch===searchEpoch)formMsg(e.message,true)}
 finally{if(epoch===searchEpoch)$('[data-search]').disabled=!imdbConfigured&&!tmdbConfigured}
}
$('[data-search]').onclick=search;
$('[data-query]').onkeydown=e=>{if(e.key==='Enter'){e.preventDefault();search()}};
form.onsubmit=async e=>{
 e.preventDefault();if(busy)return;busy=true;$('[data-submit]').disabled=true;formMsg('Enregistrement…');
 const cat=categories.find(c=>c.id===controls.categoryId.value),payload={categoryId:controls.categoryId.value,title:controls.title.value,year:Number(controls.year.value),imdbId:controls.imdbId.value||null,tmdbId:cat?.tmdbMode==='none'?null:controls.tmdbId.value||null,tmdbKind:controls.tmdbKind.value,posterPath,imdbPosterUrl};
 try{await request(editId?'requests/'+editId:'requests',editId?'PUT':'POST',payload);closeForm();tab='mine';await load('Demande enregistrée.')}
 catch(err){formMsg(err.message,true);if(err.status===409&&err.message.includes('déjà présent')){const title=controls.title.value;$('[data-form-message]').append(document.createTextNode(' '),button('Demander une langue',()=>{openLanguage();$('[data-library-query]').value=title;searchLibrary()}))}}
 finally{busy=false;$('[data-submit]').disabled=false}
};
async function mutate(fn,success,patch){
 if(busy)return;busy=true;
 const priorToken=loadedToken,token=resetSession(),epoch=loadEpoch;
 if(!token||priorToken!==token){busy=false;await load();msg('La session a changé. Réessayez.',true);return}
 try{
  const result=await fn();
  // Do not patch over an overlapping full refresh or a changed session.
  if(patch&&token===loadedToken&&token===window.ApiClient?.accessToken?.()&&epoch===loadEpoch&&!loadingEpoch&&patch(result)){
   stats=null;statsEpoch++;draw();if(tab==='stats')await loadStats();msg(success);
  }else await load(success);
 }catch(e){if(authFailure(e,loadedToken)){if(e.status===401||window.ApiClient?.accessToken?.()!==loadedToken){items=[];$('[data-new]').disabled=true;$('[data-new-language]').disabled=true}forgetPrivate()}msg(e.message,true);draw()}finally{busy=false}
}
function patchRow(id,changes){
 const index=items.findIndex(r=>r.id===id);if(index<0)return false;
 items[index]={...items[index],...changes};
 if(adminItems.has(id))adminItems.set(id,{...adminItems.get(id),...changes});
 return true;
}
function patchVote(id,result){return Number.isInteger(result.votes)&&typeof result.voted==='boolean'&&patchRow(id,{votes:result.votes,voted:result.voted})}
function patchStatus(id,result){
 if(!Object.hasOwn(statusLabels,result.status)||typeof result.archived!=='boolean')return false;
 const changes={status:result.status,archived:result.archived};if(result.status!=='pending')changes.edit=null;
 return patchRow(id,changes);
}
function patchDelete(id,result){if(result.ok!==true)return false;items=items.filter(r=>r.id!==id);adminItems.delete(id);return true;}

const lf=$('[data-language-entry]'),lc=lf.elements;
let languageData=null,languageEdit=null,languageEpoch=0;
const typeName=t=>({audio:'Audio',subtitle:'Sous-titres',content:'Nouveau contenu'}[t]||'Nouveau contenu');
const languageName=(code,fallback)=>{try{return new Intl.DisplayNames(['fr'],{type:'language',fallback:'none'}).of(code)||fallback||code}catch{return fallback||code}};
const scopeName=s=>({Movie:'Film',Video:'Vidéo',Series:'Série',Season:'Saison',Episode:'Épisode'}[s]||s);
const languageMsg=(t,e=false)=>msg(t,e,$('[data-language-message]'));
function closeLanguage(){languageEpoch++;languageData=null;languageEdit=null;lf.reset();$('[data-language-form]').hidden=true;$('[data-library-results]').replaceChildren();$('[data-library-selected]').textContent='';$('[data-language-fields]').hidden=true;$('[data-language-submit]').disabled=true;$('[data-language-coverage]').textContent='';languageMsg('')}
function openLanguage(id=null,edit=null,type='audio',lang=''){
 closeForm();closeLanguage();languageEdit=edit;tab=edit?'mine':'active';draw();
 $('[data-language-title]').textContent=edit?'Modifier la demande de langue':'Demander une langue';$('[data-language-form]').hidden=false;$('[data-library-query]').value='';
 $('[data-language-submit]').textContent=edit?'Enregistrer':'Envoyer la demande';
 if(id)selectLibrary(id,type,lang);
 $('[data-language-form]').scrollIntoView?.({behavior:'smooth',block:'start'});
}
async function searchLibrary(){
 const q=$('[data-library-query]').value.trim(),epoch=++languageEpoch;
 languageData=null;$('[data-library-selected]').textContent='';$('[data-language-fields]').hidden=true;$('[data-language-submit]').disabled=true;$('[data-language-coverage]').textContent='';
 if(q.length<2){languageMsg('Saisissez au moins deux caractères.',true);return}
 languageMsg('Recherche dans Jellyfin…');
 try{const rows=await request('library-search','GET',undefined,{q});if(epoch!==languageEpoch)return;
 const box=$('[data-library-results]');box.replaceChildren();for(const r of rows){const b=button(null,()=>selectLibrary(r.id),'cr-button cr-result');const d=el('div');d.append(el('strong',r.title),el('div',[scopeName(r.scope),r.year].filter(Boolean).join(' · '),'cr-muted'));b.append(libraryPoster(r.imageItemIds,r.title),d);box.append(b)}
 languageMsg(rows.length?'Sélectionnez le contenu concerné.':'Aucun contenu trouvé dans votre bibliothèque.');
 }catch(e){if(epoch===languageEpoch)languageMsg(e.message,true)}
}
async function selectLibrary(id,type='audio',lang=''){
 const epoch=++languageEpoch;languageData=null;$('[data-language-submit]').disabled=true;$('[data-language-fields]').hidden=true;$('[data-library-selected]').textContent='';$('[data-language-coverage]').textContent='';languageMsg('Vérification des pistes…');
 try{const data=await request('language-options/'+id);if(epoch!==languageEpoch)return;
 languageData=data;$('[data-library-results]').replaceChildren();$('[data-library-selected]').textContent=data.item.title+' · '+scopeName(data.item.scope);lc.requestType.value=type;$('[data-language-fields]').hidden=false;fillLanguages(lang);languageMsg(data.total?'':'Aucun épisode disponible.',!data.total);
 }catch(e){if(epoch===languageEpoch)languageMsg(e.message,true)}
}
function fillLanguages(preferred=''){
 if(!languageData)return;const d=languageData,counts=d[lc.requestType.value]||{},selected=preferred||lc.trackLanguage.value;
 const codes=[...new Set(['fr','en',d.originalLanguage].filter(Boolean))];
 const ordered=codes.map(code=>({code,name:code==='fr'?'Français':code==='en'?'Anglais':'VO ('+languageName(code,d.languages?.find(x=>x.code===code)?.name)+')'}));
 lc.trackLanguage.replaceChildren(opt('','Choisir une langue'),...ordered.map(x=>{const n=counts[x.code]||0,o=opt(x.code,x.name+(x.code===d.originalLanguage&&['fr','en'].includes(x.code)?' (VO)':'')+' · '+n+'/'+d.total+' disponible'+(n>1?'s':''));o.disabled=!d.total||n>=d.total;return o}));
 if(selected&&[...lc.trackLanguage.options].some(o=>o.value===selected&&!o.disabled))lc.trackLanguage.value=selected;
 updateCoverage();
}
function updateCoverage(){
 const d=languageData,code=lc.trackLanguage.value;
 if(!d)return;const n=(d[lc.requestType.value]||{})[code]||0;
 $('[data-language-submit]').disabled=!code||!d.total||n>=d.total;
 $('[data-language-coverage]').textContent=(code? (d.total-n)+' sur '+d.total+' contenu(s) sans cette piste. ':'')+(!d.originalLanguage?'Langue originale non renseignée. Seuls le français et l’anglais sont proposés.':'');
}
$('[data-new-language]').onclick=()=>openLanguage();
$('[data-language-cancel]').onclick=closeLanguage;
$('[data-library-search]').onclick=searchLibrary;
$('[data-library-query]').onkeydown=e=>{if(e.key==='Enter'){e.preventDefault();searchLibrary()}};
lc.requestType.onchange=()=>fillLanguages();lc.trackLanguage.onchange=updateCoverage;
lf.onsubmit=async e=>{
 e.preventDefault();if(busy||!languageData||$('[data-language-submit]').disabled)return;
 busy=true;$('[data-language-submit]').disabled=true;languageMsg('Enregistrement…');
 try{await request(languageEdit?'requests/'+languageEdit:'requests',languageEdit?'PUT':'POST',{requestType:lc.requestType.value,itemId:languageData.item.id,trackLanguage:lc.trackLanguage.value,title:languageData.item.title,year:languageData.item.year||0});closeLanguage();tab='mine';await load('Demande enregistrée.')}
 catch(e){languageMsg(e.message,true);if(e.existingId){const b=button('Voir la demande et voter',async()=>{closeLanguage();tab='active';$('[data-filter]').value='';$('[data-category-filter]').value='';$('[data-status-filter]').value='';await load();[...root.querySelectorAll('[data-request-id]')].find(x=>x.dataset.requestId===e.existingId)?.scrollIntoView?.({behavior:'smooth',block:'center'})});$('[data-language-message]').append(document.createTextNode(' '),b)}}
 finally{busy=false;updateCoverage()}
};
function consumeLanguage(){try{const id=sessionStorage.getItem('msLanguageItem');if(id){sessionStorage.removeItem('msLanguageItem');openLanguage(id)}}catch{}}
root.addEventListener('media-support-language-request',()=>{if(root.isConnected&&window.ApiClient?.accessToken?.()===loadedToken)consumeLanguage()});

function drawStats(){
 const summary=$('[data-stat-summary]');summary.replaceChildren();
 const targets=['categories','months','users','types'];targets.forEach(t=>$('[data-stat-'+t+']').replaceChildren());
 if(!stats){summary.append(el('p','Statistiques en cours de chargement…','cr-muted'));return;}
 const metric=(title,val)=>{const box=el('div',null,'cr-stat-metric');box.append(el('div',title,'cr-muted'),el('strong',String(val)));summary.append(box)};
 metric('Total',stats.total);for(const [k,v] of Object.entries(statusLabels))metric(v,stats.statuses[k]||0);
 metric('Votes',stats.votes);metric('Demandeurs',stats.requesters);metric('Votants',stats.voters);
 const bars=(target,entries,format)=>{const box=$('[data-stat-'+target+']'),max=Math.max(1,...entries.map(i=>i.count));if(!entries.length){box.append(el('p','Aucune donnée','cr-muted'));return}for(const i of entries){const line=el('div',null,'cr-stat-line'),bar=el('div',null,'cr-stat-bar'),fill=el('div');fill.style.width=(100*i.count/max)+'%';bar.append(fill);line.append(el('span',format(i)),el('strong',String(i.count)),bar);box.append(line)}};
 bars('categories',stats.byCategory,i=>i.name);
 bars('types',stats.byType||[],i=>typeName(i.name));
 bars('months',stats.byMonth,i=>{const [y,m]=i.month.split('-');return m+'/'+y});
 bars('users',stats.byUser,i=>i.name+' ('+i.available+' disponible'+(i.available===1?'':'s')+')');
}
const cardSignatures=new WeakMap();
function draw(){
 if(tab==='stats'&&!isAdmin)tab='active';
 const showingStats=tab==='stats'&&isAdmin;
 $('[data-tab=stats]').hidden=!isAdmin;$('[data-stats]').hidden=!showingStats;$('[data-filters]').hidden=showingStats;$('[data-cards]').hidden=showingStats;
 if(!isAdmin){stats=null;drawStats()}

 root.querySelectorAll('[data-tab]').forEach(b=>b.setAttribute('aria-selected',String(b.dataset.tab===tab)));
 if(showingStats){drawStats();return}
 const filter=norm($('[data-filter]').value),cf=$('[data-category-filter]').value,sf=$('[data-status-filter]').value,sort=$('[data-sort]').value;
 const filtered=items.filter(r=>(tab==='mine'?r.mine:tab==='archive'?r.archived:!r.archived)&&(!filter||norm(r.title).includes(filter))&&(!cf||r.categoryId===cf)&&(!sf||r.status===sf));
 if(sort==='votes')filtered.sort((a,b)=>b.votes-a.votes);if(sort==='title')filtered.sort((a,b)=>a.title.localeCompare(b.title,'fr'));
 const list=$('[data-cards]');
 const previous=new Map([...list.querySelectorAll('[data-request-id]')].map(n=>[n.dataset.requestId,n]));
 if(!filtered.length){const message=tab==='archive'?'Aucune demande archivée.':tab==='mine'?'Vous n’avez aucune demande ici.':'Aucune demande à afficher.';if(list.children.length!==1||list.firstElementChild.textContent!==message)list.replaceChildren(el('div',message,'cr-empty'));return}
 const next=filtered.map(r=>{
  const signature=JSON.stringify([r,isAdmin,adminItems.get(r.id)]);
  const old=previous.get(r.id);
  if(old&&cardSignatures.get(old)===signature)return old;
  const card=el('article',null,'cr-card'),body=el('div',null,'cr-card-body'),st=el('span',statusLabels[r.status]||r.status,'cr-status');st.dataset.status=r.status;card.dataset.requestId=r.id;cardSignatures.set(card,signature);
  body.append(el('h3',r.title),el('div',[r.year||null,r.category].filter(Boolean).join(' · '),'cr-muted'),st);
  body.append(el('div',typeName(r.requestType)+(r.trackLanguage?' · '+languageName(r.trackLanguage):''),'cr-muted'));
  const external=el('div',null,'cr-external');
  const link=(name,url)=>{const a=el('a',name);a.href=url;a.target='_blank';a.rel='noopener noreferrer';a.title='Ouvrir sur '+name+' (nouvel onglet)';external.append(a)};
  if(/^tt[0-9]{5,12}$/.test(r.imdbId||''))link('IMDb','https://www.imdb.com/title/'+r.imdbId+'/');
  if(/^[1-9][0-9]{0,9}$/.test(String(r.tmdbId||''))&&['movie','tv'].includes(r.tmdbKind))link('TMDB','https://www.themoviedb.org/'+r.tmdbKind+'/'+r.tmdbId);
  if(external.childElementCount)body.append(external);
  const actions=el('div',null,'cr-actions'),v=button((r.voted?'✓ ':'')+r.votes+(r.votes===1?' vote':' votes'),()=>mutate(()=>request('requests/'+r.id+'/vote','PUT',{vote:!r.voted}),'Vote enregistré.',result=>patchVote(r.id,result)),'cr-button cr-vote');
  v.disabled=r.archived||r.mine;v.setAttribute('aria-pressed',String(r.voted));v.title=r.mine?'Vous êtes à l’origine de cette demande':r.archived?'Demande archivée':'Soutenir cette demande';actions.append(v);
  if(r.mine)actions.append(el('span','Ma demande','cr-muted'));
  if(isAdmin||r.edit){actions.append(button('Modifier',()=>openForm(r.id)),button('Supprimer',()=>{if(confirm('Supprimer définitivement cette demande ?'))mutate(()=>request('requests/'+r.id,'DELETE'),'Demande supprimée.',result=>patchDelete(r.id,result))}))}
  body.append(actions);
  if(isAdmin){
   const info=adminItems.get(r.id),panel=el('div',null,'cr-admin');panel.append(el('div','Demandé par : '+(info?.owner||'Indisponible'),'cr-muted'));
   const select=el('select');select.setAttribute('aria-label','Statut de '+r.title);for(const [k,v] of Object.entries(statusLabels))select.append(opt(k,v));select.value=r.status;select.onchange=async()=>{if(busy){select.value=r.status;return}const value=select.value;select.disabled=true;await mutate(()=>request('admin/requests/'+r.id+'/status','PUT',{status:value}),'Statut mis à jour.',result=>patchStatus(r.id,result));select.value=items.find(x=>x.id===r.id)?.status||r.status;select.disabled=false};panel.append(select);body.append(panel);
  }
  card.append(libraryPoster(r.imageItemIds,r.title,r.posterPath,r.imdbPosterUrl),body);return card;
 });
 for(let i=0;i<next.length;i++){const old=list.children[i];if(old!==next[i])list.insertBefore(next[i],old||null)}
 while(list.children.length>next.length)list.lastElementChild.remove();
}
function forgetPrivate(){
 $('[data-cards]').replaceChildren();isAdmin=false;adminItems.clear();stats=null;statsEpoch++;if(tab==='stats')tab='active';draw();
}
function resetSession(){
 const token=window.ApiClient?.accessToken?.()||null;
 if(token!==loadedToken){loadedToken=token;items=[];categories=[];closeLanguage();closeForm();forgetPrivate();$('[data-new]').disabled=true;$('[data-new-language]').disabled=true;}
 return token;
}
function authFailure(e,token){return window.ApiClient?.accessToken?.()!==token||[401,403].includes(e.status)}
async function loadStats(){
 if(!isAdmin)return;const token=resetSession();if(!isAdmin||!token)return;
 const epoch=++statsEpoch;msg('Actualisation des statistiques…');
 try{const data=await request('admin/statistics');if(epoch!==statsEpoch||token!==loadedToken)return;stats=data;if(tab==='stats')drawStats();msg('')}
 catch(e){if(epoch!==statsEpoch)return;if(authFailure(e,token))forgetPrivate();msg(e.message,true)}
}
async function load(message){
 const token=resetSession(),epoch=++loadEpoch;loadingEpoch=epoch;msg('Actualisation…');statsEpoch++;
 try{
  const d=await request('board');if(epoch!==loadEpoch)return;
  categories=d.categories;items=d.requests;isAdmin=d.admin;tmdbConfigured=d.tmdbConfigured;imdbConfigured=d.imdbConfigured;$('[data-new]').disabled=false;$('[data-new-language]').disabled=false;consumeLanguage();
  if(!isAdmin){adminItems.clear();stats=null;if(tab==='stats')tab='active'}
  const select=$('[data-category-filter]'),previous=select.value;select.replaceChildren(opt('','Toutes les catégories'),...categories.map(c=>opt(c.id,c.name)));select.value=previous;
  $('[data-credit]').hidden=!tmdbConfigured&&!items.some(r=>r.posterPath);$('[data-imdb-credit]').hidden=!imdbConfigured&&!items.some(r=>r.imdbPosterUrl);
  // Keep the existing DOM while server requests are pending. Refresh only after a response.
  if(!isAdmin){draw();msg(message||'');return}
  const jobs=[(Array.isArray(d.adminRequests)?Promise.resolve(d.adminRequests):request('admin/requests')).then(privateRows=>{if(epoch!==loadEpoch)return;adminItems=new Map(privateRows.map(r=>[r.id,r]));if(tab!=='stats')draw()})];
  if(tab==='stats')jobs.push(request('admin/statistics').then(latest=>{if(epoch!==loadEpoch)return;stats=latest;if(tab==='stats')draw()}));
  else draw();
  const results=await Promise.allSettled(jobs);if(epoch!==loadEpoch)return;
  const error=results.find(x=>x.status==='rejected');
  if(error){if(authFailure(error.reason,token))forgetPrivate();msg(error.reason.message,true);return}
  msg(message||'');
 }catch(e){if(epoch===loadEpoch){if(authFailure(e,token)){items=[];forgetPrivate();$('[data-new]').disabled=true;$('[data-new-language]').disabled=true}msg(e.message,true)}}finally{if(loadingEpoch===epoch)loadingEpoch=0}
}
root.querySelectorAll('[data-tab]').forEach(b=>b.onclick=()=>{resetSession();tab=b.dataset.tab;if(tab==='stats'){closeForm();closeLanguage();draw();loadStats()}else{statsEpoch++;draw();msg('')}});
$('[data-filter]').oninput=draw;for(const n of ['category-filter','status-filter','sort'])$('[data-'+n+']').onchange=draw;
$('[data-refresh]').onclick=()=>load();$('[data-stats-refresh]').onclick=()=>load();
load();
})();
