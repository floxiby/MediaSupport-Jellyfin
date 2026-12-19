(function(){
'use strict';
if(window.__mediaSupportInstalled)return;window.__mediaSupportInstalled=true;
window.__mediaSupportVersion='0.6.1';
const statuses={open:'Ouvert',progress:'En cours',waiting:"En attente d’infos",resolved:'Résolu',rejected:'Rejeté'};
const guid=x=>typeof x==='string'&&/^(?:[0-9a-f]{32}|[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})$/i.test(x);
const el=(tag,text,cls)=>{const n=document.createElement(tag);if(text!=null)n.textContent=text;if(cls)n.className=cls;return n};
const apiClient=()=>window.ApiClient;
const device=()=>{try{return apiClient()?.deviceId?.()||null}catch{return null}};
async function request(path,method='GET',body){
 const a=apiClient(),token=a?.accessToken?.();if(!token)throw Error('Connectez-vous à Jellyfin.');
 const response=await fetch(a.getUrl('MediaSupport/issues'+(path?'/'+path:'')),{method,headers:{Authorization:'MediaBrowser Token="'+token+'"',Accept:'application/json',...(body===undefined?{}:{'Content-Type':'application/json'})},body:body===undefined?undefined:JSON.stringify(body),cache:'no-store',credentials:'same-origin'});
 if(apiClient()?.accessToken?.()!==token)throw Error('La session a changé.');
 const result=await response.json().catch(()=>({}));if(!response.ok)throw Error(result.error||result.title||('HTTP '+response.status));return result;
}
function current(){
 const hash=location.hash;if(!/(?:^#\/?|\/)details(?:\.html)?\?/i.test(hash)&&!/(?:^|\/)details(?:\.html)?$/i.test(location.pathname))return null;
 const query=hash.includes('?')?hash.slice(hash.indexOf('?')+1):location.search.slice(1),id=new URLSearchParams(query).get('id');
 if(!guid(id)||!apiClient()?.accessToken?.())return null;
 const pages=[...document.querySelectorAll('#itemDetailPage,.itemDetailPage')];const page=pages.reverse().find(x=>!x.classList.contains('hide')&&!x.classList.contains('view-hidden')&&!x.hidden&&x.getAttribute('aria-hidden')!=='true');
 if(!page)return null;
 const source=page.querySelector('.selectSource')?.value;
 return {page,id:guid(source)?source:id,route:id,token:apiClient().accessToken()};
}
let pending=null,queued=false,last=null,sequence=0,dialog=null;
function refresh(force=false){
 const v=current();
 if(!v){document.querySelectorAll('[data-ms-warning]').forEach(x=>x.remove());last=null;sequence++;return}
 if(!v.page.querySelector('.trackSelections,.detailSectionContent'))return;
 const key=v.id+'|'+v.route,changed=!last||last.key!==key||last.token!==v.token||last.page!==v.page;
 if(changed){document.querySelectorAll('[data-ms-warning]').forEach(x=>x.remove());last=null}
 if(!force&&!changed&&Date.now()-last.at<30000)return;
 last={key,token:v.token,page:v.page,at:Date.now()};const seq=++sequence;
 request('warning/'+v.id).then(data=>{
  const now=current();if(seq!==sequence||!now||now.id!==v.id||now.page!==v.page||now.token!==v.token)return;
  v.page.querySelector('[data-ms-warning]')?.remove();
  if(!data.count)return;
  const target=v.page.querySelector('.trackSelections')||v.page.querySelector('.detailSectionContent');if(!target)return;
  const box=el('div',null,'mediaSupportWarning');box.dataset.msWarning='1';box.setAttribute('role','status');
  box.style.cssText='display:flex;align-items:flex-start;gap:.55em;padding:.65em .8em;border-left:3px solid #e6b056;border-radius:4px;background:rgba(230,176,86,.11);margin:0 0 .85em;font-size:.9em;';
  const icon=el('span',null,'material-icons report_problem');icon.setAttribute('aria-hidden','true');icon.style.color='#e6b056';
  const lines=el('div'),word=data.status==='resolved'?'Problème résolu':'Problème potentiel';
  lines.append(el('div',word+' · '+data.count+' signalement'+(data.count>1?'s':'')+' · '+(statuses[data.status]||'')));
  for(const ep of data.episodes||[]){const node=el('div','Saison '+(ep.season??'?')+' - Épisode '+ep.episode+' · '+(statuses[ep.status]||'')+(ep.count>1?' ('+ep.count+')':''));node.style.opacity='.85';node.style.marginTop='.25em';lines.append(node)}
  box.append(icon,lines);target.before(box);
 }).catch(()=>{});
}
function showReport(v){
 const valid=()=>current()?.token===v.token&&current()?.route===v.route;
 if(dialog||!valid())return;
 const d=el('dialog',null,'mediaSupportDialog');dialog=d;
 // No Jellyfin ".dialog" class: its legacy dialog manager may override position.
 // A viewport-sized top-layer container centers the independent, scrollable panel.
 const styles=(node,values)=>{for(const [k,value] of Object.entries(values))node.style.setProperty(k,value,'important')};
 styles(d,{position:'fixed',inset:'0',top:'0',left:'0',right:'0',bottom:'0',margin:'0',padding:'16px',width:'100%',height:'100%','max-width':'none','max-height':'none','box-sizing':'border-box',border:'0',background:'rgba(0,0,0,.60)',color:'inherit',transform:'none',overflow:'hidden','z-index':'2147483647'});
 const panel=el('section',null,'mediaSupportReportPanel');
 styles(panel,{width:'min(100%, 540px)','max-height':'100%','min-height':'0','box-sizing':'border-box',overflow:'auto','border-radius':'10px',padding:'1.3em',background:'var(--theme-body-background,#262626)',color:'var(--theme-body-text-color,#fff)','box-shadow':'0 14px 50px #0008'});
 d.setAttribute('aria-labelledby','msReportTitle');const heading=el('h2','Signaler un problème');heading.id='msReportTitle';heading.style.marginTop='0';panel.append(heading);d.append(panel);
 const form=el('form'),field=(caption,control)=>{const label=el('label',caption);label.style.cssText='display:flex;flex-direction:column;gap:.35em;margin:.8em 0;';control.style.cssText='box-sizing:border-box;width:100%;font:inherit;padding:.6em;border:1px solid #8889;background:#8882;color:inherit;border-radius:6px;';label.append(control);return label};
 const title=el('input');title.required=true;title.maxLength=150;title.name='title';
 const explanation=el('textarea');explanation.required=true;explanation.maxLength=4000;explanation.rows=5;explanation.name='explanation';
 const info=el('p','Les informations de session et du contenu sont jointes automatiquement.');info.style.cssText='opacity:.75;font-size:.88em;';
 const message=el('p','');message.setAttribute('role','status');message.style.overflowWrap='anywhere';
 const buttons=el('div');buttons.style.cssText='display:flex;gap:.6em;justify-content:flex-end;flex-wrap:wrap;';
 const cancel=el('button','Annuler','emby-button button-flat');cancel.type='button';cancel.setAttribute('is','emby-button');
 const submit=el('button','Envoyer','emby-button button-submit raised');submit.type='submit';submit.setAttribute('is','emby-button');
 cancel.onclick=()=>d.close();buttons.append(cancel,submit);form.append(field('Titre',title),field('Explication',explanation),info,message,buttons);panel.append(form);
 d.addEventListener('click',e=>{if(e.target===d)d.close()});
 d.addEventListener('close',()=>{d.remove();if(dialog===d)dialog=null;},{once:true});
 for(const type of ['keydown','keyup','keypress','click'])d.addEventListener(type,e=>e.stopPropagation());
 form.onsubmit=async e=>{e.preventDefault();if(submit.disabled)return;submit.disabled=true;cancel.disabled=true;message.textContent='Envoi…';
  try{
   if(!valid())throw Error('La fiche ou la session a changé.');
   const payload={title:title.value,explanation:explanation.value,itemId:v.id,deviceId:device()};
   await request('','POST',payload);message.textContent='Signalement envoyé.';refresh(true);setTimeout(()=>{if(d.open)d.close()},700);
  }catch(err){message.textContent=err.message;submit.disabled=false;cancel.disabled=false}
 };
 document.body.append(d);
 try{d.showModal();styles(d,{display:'grid','place-items':'center'});title.focus()}catch{d.remove();dialog=null}
}
// Plugin Pages populates the drawer only once. Modern Jellyfin can destroy and recreate it.
// Keep only our two entries present, using the existing Plugin Pages route and respecting login.
const menuEntries=[['/ContentRequests/page','Demande de contenu','playlist_add'],['/MediaSupport/issues/page','Signalements','report_problem']];
function ensureMenu(){
 const token=apiClient()?.accessToken?.();
 const drawers=[...document.querySelectorAll('.mainDrawer-scrollContainer')];
 for(const drawer of drawers){
  const preferences=drawer.querySelector('a[href="#/mypreferencesmenu"],a[href="#/mypreferencesmenu.html"]');
  const userOptions=drawer.querySelector('.userMenuOptions');
  if(!token||!userOptions&&!preferences){drawer.querySelectorAll('[data-ms-menu]').forEach(x=>x.remove());continue}
  const modern=!!preferences;
  const linksByPath=new Map();
  for(const a of drawer.querySelectorAll('a[href]')){
   const href=a.getAttribute('href');if(!href.includes('pageUrl'))continue;
   const path=new URLSearchParams(href.split('?')[1]||'').get('pageUrl');
   if(!linksByPath.has(path))linksByPath.set(path,[]);linksByPath.get(path).push(a);
  }
  for(const [path,label,icon] of menuEntries){
   const links=linksByPath.get(path)||[];
   const fallback=links.filter(a=>a.hasAttribute('data-ms-menu')),native=links.some(a=>!a.hasAttribute('data-ms-menu'));
   if(native){fallback.forEach(a=>a.remove());continue}
   if(fallback.length){fallback.slice(1).forEach(a=>a.remove());continue}
   const a=el('a',null,modern?'MuiButtonBase-root MuiMenuItem-root MuiMenuItem-gutters':'lnkMediaFolder navMenuOption');
   a.dataset.msMenu=path;a.href='#/userpluginsettings.html?pageUrl='+path;
   const symbol=el('span',null,modern?'material-icons '+icon:'material-icons navMenuOptionIcon '+icon);symbol.setAttribute('aria-hidden','true');
   if(modern){a.setAttribute('role','menuitem');const i=el('div',null,'MuiListItemIcon-root');i.append(symbol);const t=el('div',null,'MuiListItemText-root');t.append(el('span',label,'MuiTypography-root MuiTypography-body1 MuiListItemText-primary'));a.append(i,t)}
   else{a.setAttribute('is','emby-linkbutton');a.append(symbol,el('span',label,'sectionName navMenuOptionText'))}
   a.addEventListener('click',()=>{document.querySelector('#app-user-menu > .MuiBackdrop-root')?.click()});
   if(modern){const previous=drawer.querySelector('[data-ms-menu="/ContentRequests/page"]');(path!='/ContentRequests/page'&&previous?previous:preferences).after(a)}else{const container=drawer.querySelector('.pluginMenuOptions:not(.marker)');if(container)container.append(a);else{const previous=drawer.querySelector('[data-ms-menu="/ContentRequests/page"]');(path!='/ContentRequests/page'&&previous?previous:userOptions).after(a)}}
  }
 }
}
function attach(){
 if(!pending)return;
 if(Date.now()>pending.until){pending=null;return}
 const v=current();if(!v||v.route!==pending.v.route||v.token!==pending.v.token){pending=null;return}
 const sheets=[...document.querySelectorAll('.actionSheet')].filter(s=>!pending.old.has(s));
 for(const sheet of sheets){
  const scroller=sheet.querySelector('.actionSheetScroller');if(!scroller)continue;
  const native=scroller.querySelector('.actionSheetMenuItem[data-id]');if(!native)continue;
  // Only a newly opened item context menu, not an unrelated language or settings dialog.
  if(![...scroller.querySelectorAll('[data-id]')].some(b=>['addtocollection','addtoplaylist','download','downloadall','edit','editimages','identify','moremediainfo','refresh','share','queue','shuffle','album','artist','delete','playallfromhere','copy-stream','resume','instantmix','queuenext','lyrics','editplaylist','editsubtitles','editlyrics','removefromplaylist','removefromcollection'].includes(b.getAttribute('data-id'))))continue;
  if(scroller.querySelector('[data-ms-report]')){pending=null;return}
  const saved=pending.v;pending=null;
  const b=el('button',null,native.className);b.setAttribute('is','emby-button');b.type='button';b.dataset.id='media-support-report';b.dataset.msReport='1';
  const icon=el('span',null,'actionsheetMenuItemIcon listItemIcon listItemIcon-transparent material-icons report_problem');icon.setAttribute('aria-hidden','true');
  const body=el('div',null,'listItemBody actionsheetListItemBody');body.append(el('div','Signaler un problème','listItemBodyText actionSheetItemText'));b.append(icon,body);
  b.addEventListener('click',()=>{let opened=false;const open=()=>{if(opened)return;opened=true;showReport(saved)};sheet.addEventListener('close',open,{once:true});setTimeout(()=>{if(!sheet.isConnected||!sheet.open)open()},350)});
  scroller.append(b);
  const lang=el('button',null,native.className);lang.setAttribute('is','emby-button');lang.type='button';lang.dataset.id='media-support-language';lang.dataset.msLanguage='1';
  const li=el('span',null,'actionsheetMenuItemIcon listItemIcon listItemIcon-transparent material-icons translate');li.setAttribute('aria-hidden','true');
  const lb=el('div',null,'listItemBody actionsheetListItemBody');lb.append(el('div','Demander une langue','listItemBodyText actionSheetItemText'));lang.append(li,lb);
  lang.addEventListener('click',()=>{if(apiClient()?.accessToken?.()!==saved.token)return;try{sessionStorage.setItem('msLanguageItem',saved.route)}catch{return}location.hash='#/userpluginsettings.html?pageUrl=/ContentRequests/page';[...document.querySelectorAll('[data-cr-board][data-cr-ready]')].at(-1)?.dispatchEvent(new Event('media-support-language-request'))});
  scroller.append(lang);break;
 }
}
function schedule(){if(queued)return;queued=true;requestAnimationFrame(()=>{queued=false;ensureMenu();attach();refresh()})}
document.addEventListener('click',e=>{const b=e.target.closest?.('.btnMoreCommands');if(!b)return;const v=current();if(!v||!v.page.contains(b))return;pending={v,old:new Set(document.querySelectorAll('.actionSheet')),until:Date.now()+10000};schedule()},true);
document.addEventListener('change',e=>{if(e.target.matches?.('.selectSource')){last=null;refresh(true)}},true);
window.addEventListener('hashchange',()=>{pending=null;last=null;if(dialog?.open)dialog.close();schedule()});
const relevant='.mainDrawer-scrollContainer,.userMenuOptions,.pluginMenuOptions,.itemDetailPage,#itemDetailPage,.actionSheet';
const observer=new MutationObserver(records=>{
 if(records.some(r=>{
  const target=r.target;if(target.nodeType!==1)return false;
  if(r.type==='attributes')return target.matches?.(relevant)||target.matches?.('.trackSelections,.detailSectionContent');
  if(target.closest?.('.mainDrawer-scrollContainer,.actionSheet'))return true;
  const selectors=relevant+',.trackSelections,.detailSectionContent,.selectSource';
  return [...r.addedNodes,...r.removedNodes].some(n=>n.nodeType===1&&(n.matches?.(selectors)||n.querySelector?.(selectors)));
 }))schedule();
});
observer.observe(document.documentElement,{childList:true,subtree:true,attributes:true,attributeFilter:['class','hidden','aria-hidden']});
// A low-rate retry also covers auth coming online without any DOM mutations.
setInterval(schedule,10000);schedule();
})();
