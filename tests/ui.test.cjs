const assert=require('node:assert/strict');
const fs=require('node:fs');
const {JSDOM}=require(process.env.JSDOM_MODULE||'jsdom');
const tick=()=>new Promise(r=>setTimeout(r,20));
const deferred=()=>{let resolve;const promise=new Promise(r=>resolve=r);return {promise,resolve}};
const categories=[{id:'film',name:'Film',enabled:true,tmdbMode:'movie'},{id:'livre',name:'Livre',enabled:true,tmdbMode:'none'}];
const readPage=file=>fs.readFileSync(file,'utf8').replace('<!--MEDIA_SUPPORT_SCRIPT-->',()=>'<script>(function(){'+fs.readFileSync('www/page-common.js','utf8')+'\n'+fs.readFileSync(file.replace(/\.html$/,'.js'),'utf8')+'\n})();</script>');
const make=(file,fetch)=>new JSDOM(readPage(file),{
 url:'https://jellyfin.example/web/',runScripts:'dangerously',
 beforeParse(w){w.ApiClient={accessToken:()=> 'test',getUrl:(p,params)=>'https://jellyfin.example/'+p+(params?'?'+new URLSearchParams(params):'')};w.fetch=async(url,options)=>fetch(new URL(url),options);w.HTMLElement.prototype.scrollIntoView=function(){};w.confirm=()=>true;}
});
const response=d=>({ok:true,status:200,json:async()=>d});
(async()=>{
 let created=null,voted=false,admin=false,source=null,slowStats=null,slowBoard=null,original="en",showSecond=false,boardLoads=0,privateLoads=0;
 const imageId='aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', fallbackId='bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb';
 const row={imageItemIds:[imageId,fallbackId],id:'r1',title:'<img src=x onerror=alert(1)>',year:2020,categoryId:'film',category:'Film',status:'pending',votes:2,voted:false,mine:false,posterPath:null,imdbId:'tt1234567',tmdbId:'1234',tmdbKind:'movie'};
 const board=make('www/requests.html',(url,o)=>{
  const p=url.pathname;
  if(p.endsWith('/board')){boardLoads++;const result=response({admin,tmdbConfigured:true,imdbConfigured:true,categories,adminRequests:admin?[{id:'r1',owner:'SecretUser',content:{categoryId:'film',title:'Test',year:2020},status:'pending'}]:null,requests:[{...row,voted},...(showSecond?[{...row,id:"r2",title:"Autre demande",imageItemIds:[]}]:[])]});return slowBoard?slowBoard.promise.then(()=>result):result}
  if(p.endsWith('/library-search'))return response([{id:'media1',title:'Film VO',year:2020,scope:'Movie',imageItemIds:[imageId]}]);
  if(p.endsWith('/language-options/media1'))return response({item:{id:'media1',title:'Film VO',year:2020,scope:'Movie'},originalLanguage:original,total:1,audio:{en:1},subtitle:{},languages:[{code:'en',name:'English'},{code:'fr',name:'French'},{code:'ja',name:'Japanese'},{code:'de',name:'German'}]});
  if(p.endsWith('/search')){source=url.searchParams.get('source');return response(url.searchParams.get('q')==='Another Film'?[{title:'Another Film',year:2022,tmdbId:null,tmdbKind:'movie',imdbId:'tt2345678',posterPath:null,imdbPosterUrl:'https://m.media-amazon.com/images/M/a.jpg',source:'imdb'}]:[{title:'Le Film',year:2021,tmdbId:'1234',tmdbKind:'movie',imdbId:'tt1234567',posterPath:'/a.jpg',source:'tmdb'}])}
  if(p.endsWith('/vote')){voted=JSON.parse(o.body).vote;return response({votes:voted?3:2,voted})}
  if(p.endsWith('/admin/statistics')){const result=response({total:1,statuses:{pending:1,accepted:0,refused:0,available:0},votes:2,requesters:1,voters:2,byCategory:[{name:'Film',count:1}],byMonth:[{month:'2026-12',count:1}],byUser:[{name:'SecretUser',count:1,available:0}]});return slowStats?slowStats.promise.then(()=>result):result}
  if(p.endsWith('/admin/requests')){privateLoads++;return response([{id:'r1',owner:'SecretUser',content:{categoryId:'film',title:'Test',year:2020},status:'pending'}]);}
  if(p.endsWith('/requests')&&o.method==='POST'){created=JSON.parse(o.body);return response({id:'r2'})}
  throw Error('Unexpected '+p);
 });
 const doc=board.window.document,q=s=>doc.querySelector(s);
 await tick();
 assert.ok(q('.cr-card img').src.includes('/Items/'+imageId+'/Images/Primary'));q('.cr-card img').dispatchEvent(new board.window.Event('error'));assert.ok(q('.cr-card img').src.includes('/Items/'+fallbackId+'/Images/Primary'));q('.cr-card img').dispatchEvent(new board.window.Event('error'));assert.equal(q('.cr-card img'),null);assert.equal(q('.cr-card h3').textContent,row.title);assert.equal(doc.querySelectorAll('.cr-card h3 img').length,0);
 assert.ok(!doc.body.textContent.includes('SecretUser'));assert.equal(q('[data-tab=stats]').hidden,true);
 const links=[...doc.querySelectorAll('.cr-external a')];assert.equal(links.length,2);assert.equal(links[0].href,'https://www.imdb.com/title/tt1234567/');assert.equal(links[1].href,'https://www.themoviedb.org/movie/1234');assert.ok(links.every(a=>a.target==='_blank'&&a.rel.includes('noopener')));
 showSecond=true;q('[data-refresh]').click();await tick();const unchanged=q('[data-request-id=r2]');const changed=q('[data-request-id=r1]'),beforeVoteLoads=boardLoads;q('.cr-vote').click();await tick();assert.equal(voted,true);assert.equal(boardLoads,beforeVoteLoads);assert.equal(q('[data-request-id=r2]'),unchanged);assert.notEqual(q('[data-request-id=r1]'),changed);showSecond=false;q('[data-refresh]').click();await tick();console.log('PASS UI: unchanged card preserved during vote refresh');
 q('[data-new]').click();assert.equal(q('[data-source]'),null);assert.equal(q('[data-hint]'),null);q('[data-query]').value='Le Film';q('[data-search]').click();await tick();q('.cr-result').click();
 assert.equal(source,'auto');assert.equal(q('[name=title]').value,'Le Film');assert.equal(q('[name=year]').value,'2021');assert.equal(q('[name=tmdbId]').value,'1234');
 const form=q('[data-entry]');form.dispatchEvent(new board.window.Event('submit',{bubbles:true,cancelable:true}));await tick();
 assert.equal(created.title,'Le Film');assert.equal(created.tmdbId,'1234');
 q('[data-new]').click();q('[data-query]').value='Another Film';q('[data-search]').click();await tick();assert.ok(!q('.cr-result').textContent.includes('IMDb'));q('.cr-result').click();
 assert.equal(q('[name=imdbId]').value,'tt2345678');assert.equal(q('[name=tmdbId]').value,'');form.dispatchEvent(new board.window.Event('submit',{bubbles:true,cancelable:true}));await tick();assert.equal(created.imdbPosterUrl,'https://m.media-amazon.com/images/M/a.jpg');assert.equal(created.tmdbId,null);
 q('[data-new-language]').click();q('[data-library-query]').value='Film VO';q('[data-library-search]').click();await tick();assert.ok(q('[data-library-results] img').src.includes('/Items/'+imageId+'/Images/Primary'));q('[data-library-results] button').click();await tick();
 const langSelect=q('[name=trackLanguage]');assert.deepEqual([...langSelect.options].map(x=>x.value),['','fr','en']);assert.ok([...langSelect.options].find(x=>x.value==='en').disabled);assert.ok([...langSelect.options].find(x=>x.value==='en').textContent.includes('VO'));langSelect.value='fr';langSelect.dispatchEvent(new board.window.Event('change'));assert.equal(q('[data-language-submit]').disabled,false);q('[data-language-entry]').dispatchEvent(new board.window.Event('submit',{bubbles:true,cancelable:true}));await tick();assert.equal(created.requestType,'audio');assert.equal(created.trackLanguage,'fr');assert.equal(created.itemId,'media1');
 for(const [orig,expected] of [['fr',['','fr','en']],['ja',['','fr','en','ja']],[null,['','fr','en']]]){
 original=orig;q('[data-new-language]').click();q('[data-library-query]').value='Film VO';q('[data-library-search]').click();await tick();q('[data-library-results] button').click();await tick();
 assert.deepEqual([...langSelect.options].map(x=>x.value),expected);
 if(orig)assert.ok([...langSelect.options].find(x=>x.value===orig).textContent.includes('VO'));else assert.ok(q('[data-language-coverage]').textContent.includes('non renseignée'));
 q('[data-language-cancel]').click();
 }
 console.log('PASS UI: French/English/other/unknown VO, deduplication and native poster fallback');
 console.log('PASS UI: existing media search, original language, available tracks disabled, missing audio request');
 q('[data-tab=active]').click();admin=true;q('[data-refresh]').click();await tick();
 assert.ok(doc.body.textContent.includes('SecretUser'));assert.equal(q('[data-tab=stats]').hidden,false);slowStats=deferred();q('[data-tab=stats]').click();await tick();assert.equal(q('[data-tab=stats]').hidden,false);assert.equal(q('[data-stats]').hidden,false);assert.equal(q('[data-tab=stats]').getAttribute('aria-selected'),'true');slowStats.resolve();slowStats=null;await tick();assert.equal(q('[data-stats]').hidden,false);assert.ok(q('[data-stat-users]').textContent.includes('SecretUser'));assert.ok(q('[data-stat-summary]').textContent.includes('Votes'));slowBoard=deferred();q('[data-stats-refresh]').click();await tick();assert.equal(q('[data-tab=stats]').hidden,false);assert.ok(q('[data-stat-users]').textContent.includes('SecretUser'));slowBoard.resolve();slowBoard=null;await tick();admin=false;q('[data-stats-refresh]').click();await tick();assert.equal(q('[data-tab=stats]').hidden,true);assert.equal(q('[data-stats]').hidden,true);assert.ok(!doc.body.textContent.includes('SecretUser'));
 q('[data-new]').click();q('[name=categoryId]').value='livre';q('[name=categoryId]').dispatchEvent(new board.window.Event('change'));assert.equal(q('[data-lookup]').hidden,true);
 assert.equal(privateLoads,0);console.log("PASS UI: admin board avoids redundant private-list fetch");
 board.window.close();
 let settings=null;const config=make('www/config.html',(url,o)=>{
  if(url.pathname.endsWith('/admin/statistics'))return response({total:2,statuses:{open:1,pending:1},votes:3,byCategory:[],byUser:[],byMonth:[],byType:[],top:[]});
  if(url.pathname.endsWith('/admin/diagnostic'))return response({version:'0.6.1',pluginPages:true,injector:true,requests:2,reports:2,integrity:{ok:true,checkedAt:'2026-12-19T10:00:00Z'},cache:{imdb:{entries:2,hits:3},tmdb:{entries:1,hits:2}}});
  if(url.pathname.includes('issues/admin/settings'))return response({resolvedDays:12});
  if(o.method==='PUT'){settings=JSON.parse(o.body);return response({ok:true})}
  return response({categories:categories.map(x=>({...x,itemKinds:[x.id==='film'?'Movie':'Book']})),allowedKinds:['Movie','Book','Video'],tmdbConfigured:true,imdbConfigured:true,language:'fr-FR',scanMinutes:15,autoDetect:true});
 });
 await tick();const cq=s=>config.window.document.querySelector(s);
 assert.equal(cq('[data-imdb-key]').value,'');assert.equal(cq('[data-token]').value,'');assert.ok(cq('[data-imdb-key]').placeholder.includes('clé enregistrée'));assert.ok(cq('[data-token]').placeholder.includes('jeton enregistré'));cq('[data-save]').click();await tick();assert.equal(settings.omdbKey,null);assert.equal(settings.tmdbToken,null);cq('[data-add]').click();assert.equal(config.window.document.querySelectorAll('.crc-cat').length,3);
 cq('[data-imdb-key]').value='testomdb';cq('[data-save]').click();await tick();assert.equal(settings.omdbKey,'testomdb');assert.equal(settings.categories.length,3);assert.equal(settings.categories[2].tmdbMode,'none');
 cq('[data-tab=stats]').click();await tick();assert.ok(cq('[data-stat-requests]').textContent.includes('Demandes de contenu'));assert.ok(cq('[data-stat-issues]').textContent.includes('Signalements'));
 cq('[data-tab=diagnostic]').click();await tick();assert.ok(cq('[data-diagnostics]').textContent.includes('0.6.1'));assert.ok(cq('[data-diagnostics]').textContent.includes('Données cohérentes'));assert.ok(cq('[data-diagnostics]').textContent.includes('3 réutilisations'));
 cq('[data-tab=backup]').click();assert.equal(cq('[data-pane=backup]').hidden,false);
 config.window.close();
 const isolated=make('www/config.html',(url,o)=>{
  if(url.pathname.includes('issues/admin/statistics'))return response({total:7,statuses:{open:7},byType:[],byUser:[],byMonth:[],top:[]});
  if(url.pathname.endsWith('/admin/statistics'))return {ok:false,status:500,json:async()=>({error:'Erreur demandes'})};
  if(url.pathname.includes('issues/admin/settings'))return response({resolvedDays:12});
  return response({categories,allowedKinds:['Movie','Book'],language:'fr-FR',scanMinutes:15,autoDetect:true});
 });
 await tick();const iso=s=>isolated.window.document.querySelector(s);iso('[data-tab=stats]').click();await tick();assert.ok(iso('[data-stat-requests]').textContent.includes('Erreur demandes'));assert.ok(iso('[data-stat-issues]').textContent.includes('Signalements'));assert.ok(iso('[data-stat-issues]').textContent.includes('7'));isolated.window.close();
 console.log('PASS UI: centralized statistics, independent errors, masked credentials without sending placeholders, diagnostic and backup tab');
 let reportAdmin=false,globalReport=null,adminCalls=0,issueStatus=null,personal=[{id:"own1",title:"Mon film",explanation:"Mon explication",status:"open",created:"2026-12-18T12:00:00Z",original:{name:"Film",kind:"Movie",year:2020},linked:{name:"Film",kind:"Movie",year:2020},linkedId:"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}];
 const issuePage=make('www/issues.html',(url,o)=>{
  const p=url.pathname;
  if(p.endsWith('/role'))return response({admin:reportAdmin});
  if(p.endsWith('/mine'))return response(personal);
  if(p.endsWith('/mine/own1')&&o.method==='PUT'){Object.assign(personal[0],JSON.parse(o.body));return response({ok:true})}
  if(p.endsWith('/mine/own1')&&o.method==='DELETE'){personal=personal.filter(r=>r.id!=='own1');return response({ok:true})}
  if(p.endsWith('/issues')&&o.method==='POST'){globalReport=JSON.parse(o.body);personal.push({id:'i1',...globalReport,status:'open',created:'2026-12-18T12:00:00Z'});return response({id:'i1'})}
  if(p.endsWith('/admin/list')){adminCalls++;return response({resolvedDays:12,issues:[{id:'i1',title:'<img src=x>',explanation:'Private explanation',ownerName:'Private User',status:issueStatus||'open',created:'2026-12-18T12:00:00Z',original:null,linked:null,context:{}}]})}
  if(p.endsWith('/admin/statistics'))return response({total:1,statuses:{open:1},hidden:0,missing:0,byType:[{name:'Global',count:1}],byUser:[{name:'Private User',count:1}],byMonth:[{month:'2026-12',count:1}],top:[]});
  if(p.endsWith('/status')&&o.method==='PUT'){issueStatus=JSON.parse(o.body).status;return response({ok:true})}
  throw Error('Unexpected '+p);
 });
 await tick();const iq=s=>issuePage.window.document.querySelector(s);
 assert.equal(iq('[data-ms-admin]').hidden,true);assert.equal(adminCalls,0);
 assert.equal(iq('[data-ms-mine]').hidden,false);assert.ok(iq('[data-ms-mine-list]').textContent.includes('Mon film'));assert.ok(iq('[data-ms-mine-list]').textContent.includes('Film'));
 const mineBox=iq('[data-ms-mine-list] .ms-case');mineBox.open=true;[...mineBox.querySelectorAll('button')].find(x=>x.textContent==='Modifier').click();
 const editForm=iq('[data-ms-own-edit]');editForm.elements.title.value='Modifié';editForm.elements.explanation.value='Nouvelle explication';editForm.dispatchEvent(new issuePage.window.Event('submit',{bubbles:true,cancelable:true}));await tick();
 assert.equal(personal[0].title,'Modifié');assert.ok(iq('[data-ms-mine-list]').textContent.includes('Modifié'));
 const refreshed=iq('[data-ms-mine-list] .ms-case');refreshed.open=true;[...refreshed.querySelectorAll('button')].find(x=>x.textContent==='Supprimer').click();await tick();assert.equal(personal.length,0);
 iq('[data-ms-new]').click();const entry=iq('[data-ms-entry]');entry.elements.title.value='Global';entry.elements.explanation.value='Un problème';entry.dispatchEvent(new issuePage.window.Event('submit',{bubbles:true,cancelable:true}));await tick();assert.equal(globalReport.itemId,null);assert.equal(globalReport.title,'Global');assert.ok(iq('[data-ms-mine-list]').textContent.includes('Global'));
 issuePage.window.close();
 reportAdmin=true;
 let slowIssueList=null,slowIssueStats=null,adminListCalls=0;
 const adminPage=make('www/issues.html',(url,o)=>{
 const p=url.pathname;if(p.endsWith('/role'))return response({admin:true});
 if(p.endsWith('/mine'))return response([]);
 if(p.endsWith('/admin/list')){adminListCalls++;const result=response({resolvedDays:12,issues:[{id:'i1',title:'<img src=x>',explanation:'Private explanation',ownerName:'Private User',status:issueStatus||'open',created:'2026-12-18T12:00:00Z',original:null,linked:null,context:{}}]});return slowIssueList?slowIssueList.promise.then(()=>result):result}
 if(p.endsWith('/admin/statistics'))return response({total:1,statuses:{open:1},hidden:0,missing:0,byType:[{name:'Global',count:1}],byUser:[{name:'Private User',count:1}],byMonth:[{month:'2026-12',count:1}],top:[]});
 if(p.endsWith('/status')){issueStatus=JSON.parse(o.body).status;return response({ok:true})}
 throw Error('Unexpected '+p);
 });
 await tick();const aq=s=>adminPage.window.document.querySelector(s);
 assert.equal(aq('[data-ms-admin]').hidden,false);assert.equal(adminPage.window.document.querySelectorAll('.ms-case img').length,0);
 assert.ok(aq('.ms-case summary').textContent.includes('<img src=x>'));
 const orig=aq('[data-ms-list] .ms-case');orig.open=true;
 const calls=adminListCalls;aq('[data-ms-tab=history]').click();assert.equal(aq('[data-ms-admin]').hidden,false);aq('[data-ms-tab=active]').click();assert.equal(adminListCalls,calls);assert.equal(aq('[data-ms-list] .ms-case').open,true);
 slowIssueList=deferred();const progressSelect=aq('[data-ms-list] .ms-case select');progressSelect.value='progress';progressSelect.dispatchEvent(new adminPage.window.Event('change'));await tick();assert.equal(aq('[data-ms-admin]').hidden,false);assert.equal(aq('[data-ms-mine]').hidden,false);assert.ok(aq('[data-ms-list] .ms-case').open);assert.ok(aq('[data-ms-list]').textContent.includes('Private explanation'));slowIssueList.resolve();slowIssueList=null;await tick();assert.ok(aq('[data-ms-list] .ms-case').open);assert.ok(aq('[data-ms-list] .ms-case summary').textContent.includes('En cours'));
 
 aq('.ms-case select').value='resolved';aq('.ms-case select').dispatchEvent(new adminPage.window.Event('change'));await tick();assert.equal(issueStatus,'resolved');
 aq('[data-ms-tab=history]').click();await tick();assert.ok(aq('.ms-case summary').textContent.includes('Résolu'));
 aq('[data-ms-tab=stats]').click();await tick();assert.ok(aq('[data-ms-stats]').textContent.includes('Private User'));adminPage.window.close();
 // Fixture follows native itemDetails and actionSheet DOM selectors.
 let report=null;
 const mediaId='aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa';
 const injector=new JSDOM('<div id="itemDetailPage"><button class="btnMoreCommands">…</button><form class="trackSelections"><select class="selectAudio"><option>Français</option></select></form></div>',{url:'https://jellyfin.example/web/#/details?id='+mediaId,runScripts:'dangerously',pretendToBeVisual:true,
 beforeParse(w){w.requestAnimationFrame=fn=>w.setTimeout(()=>fn(w.performance.now()),16);w.cancelAnimationFrame=id=>w.clearTimeout(id);w.ApiClient={accessToken:()=> 'test',deviceId:()=> 'dev1',getUrl:p=>'https://jellyfin.example/'+p};w.fetch=async(url,o)=>{if(o.method==='POST'){report=JSON.parse(o.body);return response({id:'i1'})}return response({count:1,status:'open',episodes:[{season:2,episode:3,status:'open',count:1}]})};w.HTMLDialogElement.prototype.showModal=function(){this.open=true};w.HTMLDialogElement.prototype.close=function(){this.open=false;this.dispatchEvent(new w.Event('close'))};}
 });
 injector.window.eval(fs.readFileSync('www/media-support.js','utf8'));await new Promise(r=>setTimeout(r,80));const jq=s=>injector.window.document.querySelector(s);
 assert.ok(jq('[data-ms-warning]').textContent.includes('Saison 2 - Épisode 3'));assert.equal(jq('[data-ms-report]'),null);
 jq('.btnMoreCommands').click();const sheet=injector.window.document.createElement('dialog');sheet.className='actionSheet';sheet.open=true;sheet.innerHTML='<div class="actionSheetScroller"><button class="listItem actionSheetMenuItem" data-id="addtoplaylist">Native action</button></div>';sheet.addEventListener('click',()=>sheet.close());injector.window.document.body.append(sheet);
 await new Promise(r=>setTimeout(r,80));assert.ok(jq('[data-ms-report]'));assert.ok(jq('[data-ms-language]'));jq('[data-ms-report]').click();await tick();
 const reportForm=jq('.mediaSupportDialog form');assert.ok(reportForm);assert.ok(['0','0px'].includes(jq('.mediaSupportDialog').style.inset));assert.equal(jq('.mediaSupportDialog').style.display,'grid');assert.equal(jq('.mediaSupportDialog').style.getPropertyValue('place-items'),'center');assert.ok(jq('.mediaSupportReportPanel form'));assert.ok(!jq('.mediaSupportDialog').classList.contains('dialog'));assert.equal(jq('.mediaSupportDialog').style.getPropertyPriority('position'),'important');reportForm.elements.title.value='Audio';reportForm.elements.explanation.value='Anomalie';reportForm.dispatchEvent(new injector.window.Event('submit',{bubbles:true,cancelable:true}));await tick();assert.equal(report.itemId,mediaId);assert.equal(report.deviceId,'dev1');assert.ok(!('audioSelection' in report)&&!('captureId' in report));injector.window.close();
 // Drawer replacements and late native Plugin Pages links are handled without duplication.
 const menu=new JSDOM('<div class="mainDrawer-scrollContainer"><div class="userMenuOptions"></div></div>',{url:'https://jellyfin.example/web/#/home',runScripts:'dangerously',pretendToBeVisual:true,beforeParse(w){w.requestAnimationFrame=fn=>w.setTimeout(()=>fn(w.performance.now()),16);w.cancelAnimationFrame=id=>w.clearTimeout(id);w.ApiClient={accessToken:()=> 'test'};}});
 menu.window.eval(fs.readFileSync('www/media-support.js','utf8'));await new Promise(r=>setTimeout(r,80));
 const md=menu.window.document;assert.equal(md.querySelectorAll('[data-ms-menu]').length,2);
 md.querySelector('.mainDrawer-scrollContainer').innerHTML='<div class="userMenuOptions"><a href="#/mypreferencesmenu">Préférences</a></div>';await new Promise(r=>setTimeout(r,80));assert.equal(md.querySelectorAll('[data-ms-menu]').length,2);
 const native=md.createElement('a');native.href='#/userpluginsettings.html?pageUrl=/ContentRequests/page';native.dataset.pluginPages='true';md.querySelector('.mainDrawer-scrollContainer').append(native);await new Promise(r=>setTimeout(r,80));assert.equal(md.querySelectorAll('[data-ms-menu]').length,1);assert.equal(md.querySelectorAll('a[href*="ContentRequests/page"]').length,1);
 menu.window.ApiClient.accessToken=()=>null;md.querySelector('.userMenuOptions').classList.add('changed');await new Promise(r=>setTimeout(r,80));assert.equal(md.querySelectorAll('[data-ms-menu]').length,0);menu.window.close();
 console.log('PASS UI: rebuilt menu, duplicate prevention, logout, public external links, centered detail form and personal reports');
 console.log('PASS UI: globals, admin workflow, anonymous warnings, native actionSheet injection, issue submission');
 console.log('PASS UI: safe title rendering, vote, TMDB form, unified search, admin statistics and isolation, OMDb settings, manual category, category creation');
})().catch(err=>{console.error(err);process.exit(1)});
