function supportSession(){
 const a=window.ApiClient;
 if(!a?.accessToken?.())throw Error('Connectez-vous à Jellyfin.');
 return a;
}
async function supportRequest(base,path='',method='GET',body,params){
 const a=supportSession(),token=a.accessToken();
 const response=await fetch(a.getUrl(base+(path?'/'+path:''),params||{}),{method,headers:{Authorization:'MediaBrowser Token="'+token+'"',Accept:'application/json',...(body===undefined?{}:{'Content-Type':'application/json'})},body:body===undefined?undefined:JSON.stringify(body),cache:'no-store',credentials:'same-origin'});
 const verify=()=>{if(supportSession().accessToken()!==token)throw Error('La session a changé. Rechargez la page.')};
 verify();const data=await response.json().catch(()=>({}));verify();
 if(!response.ok)throw Object.assign(Error(data.error||data.title||('Erreur HTTP '+response.status)),{status:response.status,existingId:data.existingId});
 return data;
}
