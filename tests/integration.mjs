/**
 * Runs only against a new local instance and a copy of its private config.
 * From the repository root: node tests/integration.mjs path/to/Portal.dll [old-v1.0-to-1.4.0/Portal.dll]
 */
import {spawn} from 'node:child_process'
import {once} from 'node:events'
import {createServer} from 'node:net'
import {mkdtemp, mkdir, readFile, cp, readdir, rm, access} from 'node:fs/promises'
import {resolve,join} from 'node:path'
import {randomUUID} from 'node:crypto'
import {setTimeout as pause} from 'node:timers/promises'
import assert from 'node:assert/strict'

const dll=resolve(process.argv[2]||'src/Portal/bin/Debug/net10.0/Portal.dll')
const originalDll=process.argv[3]?resolve(process.argv[3]):dll
await access(dll)
await access(originalDll)
await mkdir('.work',{recursive:true})
const work=await mkdtemp(resolve('.work','test-'))
const getPort=async()=>{const s=createServer().listen(0,'127.0.0.1');await once(s,'listening');const port=s.address().port;s.close();await once(s,'close');return port}
const base='http://127.0.0.1:'+await getPort()
let child,log='',calls=0
async function start(host,binary=dll){
  const config=join(work,host,'config')
  child=spawn('dotnet',[binary],{env:{...process.env,ASPNETCORE_URLS:base,PORTAL_CONFIG:config,
    PORTAL_RUNTIME:join(work,host,'runtime'),PORTAL_SETUP_TOKEN:'',PORTAL_TRUSTED_PROXIES:'127.0.0.1'},windowsHide:true})
  for(const s of [child.stdout,child.stderr])s.on('data',v=>log=(log+v).slice(-3600))
  for(let i=0;i<150;i++){
    if(child.exitCode!==null)throw Error(log)
    try{if((await fetch(base+'/health')).ok)return config}catch{}
    await pause(150)
  }
  throw Error('Startup timed out')
}
async function stop(){
 if(child&&child.exitCode===null&&child.signalCode===null){let p=once(child,'exit');child.kill();await p}
}
function client(){
 const cookies=new Map()
 const call=async(path,body,method=body?'POST':'GET',status=200,extra={})=>{
   const form=body instanceof FormData || body instanceof URLSearchParams
   const r=await fetch(new URL(path,base),{method,redirect:'manual',
     headers:{cookie:[...cookies].map(([k,v])=>k+'='+v).join('; '),'X-Portal':'1',...(!form&&body?{'Content-Type':'application/json'}:{}),...extra},
     body:form?body:body?JSON.stringify(body):undefined})
   for(const {0:cookie} of r.headers.getSetCookie().map(v=>v.split(';'))){
     const i=cookie.indexOf('='); cookies.set(cookie.slice(0,i),cookie.slice(i+1))
   }
   const text=await r.text()
   if(Array.isArray(status)){
     assert.ok(status.includes(r.status),method+' '+path+' returned '+r.status)
     calls++
     return r.status
   }
   assert.equal(r.status,status,method+' '+path.split('?')[0]+' returned '+r.status+', expected '+status+' '+text.slice(0,150))
   calls++
   return status===302?r.headers.get('location'):text?JSON.parse(text):undefined
 }
 return call
}
let admin
const person=client(),anon=client(),pass='Test-'+randomUUID()
const state=()=>admin('/api/admin/state')
const save=async(collection,row,status=200)=>admin('/api/admin/'+collection+'/'+row.id,row,'PUT',status)
const setDefault=(id,order,status=200,send=admin)=>send('/api/admin/categories/'+id+'/order',{order},'PUT',status)
const defaultFor=(data,id)=>data.categories.find(c=>c.id===id)?.appOrder
try {
 const first=await start('original',originalDll)
 const blank=await anon('/api/state')
 assert.equal(blank.initialized,false)
 const token=(await readFile(join(first,'setup-token.txt'),'utf8')).trim()
 const setup={username:'TestAdmin',password:pass,site:{...blank.site,publicUrl:base,proxyUrl:base},token,examples:true}
 if(originalDll===dll){
  assert.equal(blank.site.homeBackgroundMode,'cover')
  assert.equal(blank.site.loginBackgroundMode,'cover')
  await anon('/api/setup',{...setup,site:{...setup.site,homeBackgroundMode:'invalid'}},'POST',400)
 }
 await anon('/api/setup',{...setup,token:'wrong'},'POST',403)
 await anon('/api/setup',{...setup,password:'xX1'},'POST',400)
 const attempts=[client(),client()]
 const statuses=await Promise.all(attempts.map((send,i)=>
   send('/api/setup',{...setup,username:setup.username+i},'POST',[200,409])))
 assert.deepEqual([...statuses].sort(),[200,409])
 const winner=statuses.indexOf(200)
 admin=attempts[winner]
 await attempts[1-winner]('/api/admin/state',undefined,'GET',401)
 await assert.rejects(access(join(first,'setup-token.txt')),{code:'ENOENT'})
 await anon('/api/setup',setup,'POST',409)
 assert.equal((await anon('/api/state')).apps.length,3)
 assert.equal((await admin('/api/state')).apps.length,9)
 await anon('/api/admin/state',undefined,'GET',401)
 const initial=await state()
 assert.equal(initial.users.length,1)
 const [chief]=initial.users
 assert.equal(chief.username,setup.username+winner)
 await save('users',{...chief,isAdmin:false},403)
 await save('users',{...chief,enabled:false},403)
 await admin('/api/admin/users/'+chief.id,null,'DELETE',403)
 console.log('PASS  concurrent one-time bootstrap, guest catalog and administrator invariants')
 const grouped=Array.isArray(defaultFor(initial,'media'))
 if(originalDll!==dll){
  const image=new FormData()
  image.set('kind','background')
  image.set('file',new Blob([Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=','base64')]),'old.png')
  const {url}=await admin('/api/uploads',image)
  const pref={theme:'pine',layout:'rows',background:url,icons:{music:'book'},order:['music','jellyfin']}
  const mediaOrder=initial.apps.filter(a=>a.categoryId==='media').map(a=>a.id).reverse()
  if(grouped){
   await setDefault('media',mediaOrder)
   pref.categoryOrders={media:mediaOrder.slice(1).concat(mediaOrder[0])}
  }
  await admin('/api/preferences',pref,'PUT')
  await admin('/api/admin/site',{...initial.site,loginBackground:url,homeBackground:url},'PUT')
  const multi=!!initial.apps[0].categoryIds
  const ranked=initial.apps.filter(a=>pref.order.includes(a.id))
  if(multi)for(const app of ranked)await save('apps',{...app,categoryIds:['media','work']})
  const legacy=await admin('/api/state')
  const hasModes=legacy.site.homeBackgroundMode!==undefined
  await stop()
  await cp(first,join(work,'rollback','config'),{recursive:true})
  await start('original')
  if(hasModes){
   // A mode change must reuse the original authenticated session, including after an upgrade.
   for(const agent of ['Mozilla/5.0 (Android) Mobile','Mozilla/5.0 (X11; Linux x86_64)','Mozilla/5.0 (Android) Mobile']){
    const session=await admin('/api/state',null,'GET',200,{'User-Agent':agent})
    assert.equal(session.user?.id,chief.id)
   }
  }else await admin('/api/login',{username:chief.username,password:pass})
  const upgraded=await admin('/api/state')
  const expected=grouped?pref.categoryOrders:multi?{media:pref.order,work:pref.order}:{media:pref.order}
  assert.deepEqual(upgraded.preferences,{...pref,categoryOrders:expected})
  assert.deepEqual(upgraded.site,{...legacy.site,homeBackgroundMode:'cover',loginBackgroundMode:'cover'})
  assert.deepEqual(defaultFor(upgraded,'media'),grouped?mediaOrder:[])
  assert.equal((await fetch(base+url)).status,200)
  assert.deepEqual(multi?upgraded.apps:upgraded.apps.map(({categoryIds,...rest})=>rest),legacy.apps)
  if(multi)for(const app of ranked)await save('apps',app)
  assert.ok((await state()).apps.every(a=>a.categoryIds.length===1 && a.categoryIds[0]===a.categoryId))
  await admin('/api/preferences',{...pref,categoryOrders:{media:[]}},'PUT')
  delete pref.categoryOrders
  assert.deepEqual((await admin('/api/state')).preferences,pref)
  assert.deepEqual((await state()).groups,initial.groups)
  console.log('PASS  previous release upgrade preserves backgrounds, memberships, policies, icons and ordering')
 }
 const {site:siteDefaults,apps:defaults}=await state()
 assert.ok(defaults.every(a=>a.remark===''),'new and upgraded apps start with empty remarks')
 assert.equal(siteDefaults.homeBackgroundMode,'cover')
 assert.equal(siteDefaults.loginBackgroundMode,'cover')
 await admin('/api/admin/site',{...siteDefaults,homeBackgroundMode:'repeat'},'PUT',400)
 await admin('/api/admin/site',{...siteDefaults,loginBackgroundMode:null},'PUT',400)
 const family=(await state()).groups.find(g=>g.id==='family')
 const childGroup=(await state()).groups.find(g=>g.id==='children')
 const rule=(targetId,visible,access,target='app')=>({targetId,visible,access,target})
 await save('groups',{...family,minLength:3},400)
 await save('groups',{...family,minLength:4,strength:2})
 const brief={username:'ShortPolicy',groupIds:[family.id],password:'a1B2'}
 await admin('/api/admin/users',{...brief,minLength:3},'POST',400)
 await admin('/api/admin/users',{...brief,password:'a1x'},'POST',400)
 await admin('/api/admin/users',{...brief,password:'1234'},'POST',400)
 await admin('/api/admin/users',brief)
 const shortUser=client()
 await shortUser('/api/login',brief)
 const shortState=(await shortUser('/api/state')).user
 assert.equal(shortState.effective.minLength,4)
 await shortUser('/api/password',{currentPassword:brief.password,newPassword:'Ax3'},'POST',400)
 await shortUser('/api/password',{currentPassword:brief.password,newPassword:'Ax3b'})
 await admin('/api/admin/users/'+shortState.id,null,'DELETE')
 console.log('PASS  4-character group policy, length boundary, independent strength and password change')
 await save('groups',{...family,captcha:false,minLength:7,strength:1,rules:[rule('files',null,true),rule('music',null,true)]})
 await save('groups',{...childGroup,minLength:10,strength:3})
 const member={username:'林一',enabled:true,groupIds:['family','children'],rules:[rule('files',true,null),rule('music',false,null)]}
 await admin('/api/admin/users',{...member,password:'abc12345'},'POST',400)
 await admin('/api/admin/users',{...member,password:pass})
 let u=(await state()).users.find(x=>x.username===member.username)
 assert.deepEqual(u.effective,{captcha:true,minLength:10,strength:3})
 await admin('/api/admin/groups/children',null,'DELETE',409)
 const preview=()=>admin('/api/admin/preview/'+u.id)
 let decision=await preview()
 assert.equal(decision.find(a=>a.appId==='files').access,false)
 assert.equal(decision.find(a=>a.appId==='music').access,true)
 assert.equal(decision.find(a=>a.appId==='music').visible,false)
 const input={username:member.username,password:pass}
 await person('/api/login',input,'POST',400)
 const challenge=await anon('/api/captcha?username='+encodeURIComponent(input.username))
 assert.ok(challenge.required&&challenge.image.startsWith('data:image/svg+xml;base64,'))
 await person('/api/login',{...input,captchaId:challenge.id,captcha:'invalid'},'POST',400)
 u={...u,captcha:false,rules:[rule('work',false,null,'category'),rule('files',true,true)]}
 await save('users',u)
 decision=await preview()
 assert.ok(decision.find(a=>a.appId==='files').access)
 assert.equal(decision.find(a=>a.appId==='quantum').visible,false)
 await person('/api/login',input)
 await person('/api/admin/state',undefined,'GET',403)
 assert.ok(!(await person('/api/state')).apps.some(a=>a.id==='quantum'))

 // A publicly visible app must still keep its notes in the admin catalog only.
 const news=defaults.find(a=>a.id==='news')
 const readRemark=async()=>(await state()).apps.find(a=>a.id===news.id).remark
 const note='仅管理员可见\n二楼设备'
 await save('apps',{...news,remark:'  '+note+'  '})
 assert.equal(await readRemark(),note)
 const legacyApp={...news}
 delete legacyApp.remark
 await save('apps',legacyApp)
 assert.equal(await readRemark(),note,'an older editor must not erase a remark')
 for(const send of [anon,person,admin]){
  const desktop=await send('/api/state')
  assert.ok(desktop.apps.some(a=>a.id===news.id))
  assert.ok(desktop.apps.every(a=>!Object.hasOwn(a,'remark')))
  assert.ok(!JSON.stringify(desktop).includes('仅管理员可见'))
 }
 await save('apps',{...news,remark:'字'.repeat(1000)})
 await save('apps',{...news,remark:'字'.repeat(1001)},400)
 assert.equal(await readRemark(),'字'.repeat(1000))
 await save('apps',{...news,remark:' \n '})
 assert.equal(await readRemark(),'')
 console.log('PASS  admin-only multiline app remarks, legacy updates, length boundary and clearing')

 const shared={id:'shared',name:'Shared',categoryIds:['work','media','media'],url:'https://shared.example.test/',mode:'link'}
 await admin('/api/admin/apps',{...shared,categoryIds:[]},'POST',400)
 await admin('/api/admin/apps',{...shared,categoryIds:['media','absent']},'POST',400)
 await admin('/api/admin/apps',shared)
 const findShared=async send=>(await send('/api/state')).apps.filter(a=>a.id===shared.id)
 assert.deepEqual((await findShared(admin)).map(a=>a.categoryIds),[['work','media']])
 assert.deepEqual((await findShared(person)).map(a=>a.categoryIds),[['media']])
 assert.equal((await findShared(person))[0].categoryId,'media')
 assert.deepEqual((await preview()).find(a=>a.appId===shared.id).visibleCategoryIds,['media'])
 const media=['news','radio','photos','books','jellyfin','shared','music']
 const workOrder=['shared','notes','quantum','files']
 await setDefault('media',media,401,anon)
 await setDefault('media',media,403,person)
 await setDefault('media',media.slice(1),400)
 await setDefault('media',['shared',...media.slice(1)],400)
 await setDefault('media',['files',...media.slice(1)],400)
 await setDefault('media',null,400)
 await setDefault('media',media)
 await setDefault('work',workOrder)
 await save('categories',{...initial.categories.find(c=>c.id==='media'),name:'Media',appOrder:[]})
 assert.deepEqual(defaultFor(await state(),'media'),media)
 assert.deepEqual(defaultFor(await anon('/api/state'),'media'),['news','radio','jellyfin'])
 assert.deepEqual(defaultFor(await person('/api/state'),'work'),['files'])
 const rank=(categoryOrders,status=200)=>person('/api/preferences',{theme:'pine',order:['shared'],categoryOrders},'PUT',status)
 await rank({work:['shared']},400)
 await rank({media:null},400)
 await rank({media:['notes',...media.slice(1)]},400)
 await rank({media:['music',...media.slice(1)]},400)
 await rank({unknown:[]},400)
 await save('users',{...u,rules:[]})
 const personal={media:[...media].reverse(),work:[...workOrder].reverse()}
 await rank({media:personal.media})
 await rank({work:personal.work})
 await rank(undefined)
 const getRanks=async()=> (await person('/api/state')).preferences.categoryOrders
 assert.deepEqual(await getRanks(),personal)
 assert.equal((await admin('/api/state')).preferences.categoryOrders,undefined)
 await setDefault('work',[])
 assert.deepEqual(defaultFor(await state(),'work'),[])
 assert.deepEqual(await getRanks(),personal)
 await setDefault('work',workOrder)
 await save('users',{...u,rules:[...u.rules,rule('books',false,null)]})
 assert.deepEqual(await getRanks(),{media:personal.media.filter(x=>x!=='books'),work:['files']})
 await rank({media:media.filter(x=>x!=='books')})
 await save('users',{...u,rules:[]})
 assert.deepEqual(await getRanks(),{media,work:personal.work})
 const spare={id:'spare',name:'Spare',guest:true,visible:false}
 await admin('/api/admin/categories',spare)
 await save('apps',{...shared,categoryIds:['work','spare']})
 const remaining=media.filter(id=>id!=='shared')
 assert.deepEqual(await getRanks(),{media:remaining,work:personal.work})
 assert.deepEqual(defaultFor(await state(),'media'),remaining)
 await save('users',u)
 await admin('/api/admin/categories/spare',null,'DELETE',409)
 assert.deepEqual((await findShared(anon)).map(a=>a.categoryIds),[['spare']])
 assert.deepEqual(await findShared(person),[])
 await save('apps',{...shared,categoryIds:['spare','work']})
 assert.deepEqual((await state()).apps.find(a=>a.id===shared.id).categoryIds,['spare','work'])
 await save('apps',{...shared,categoryIds:['work']})
 await admin('/api/admin/categories/spare',null,'DELETE')
 await admin('/api/admin/apps/shared',null,'DELETE')
 await save('users',{...u,rules:[]})
 assert.deepEqual(await getRanks(),{media:remaining,work:personal.work.slice(0,-1)})
 assert.deepEqual(defaultFor(await state(),'work'),workOrder.slice(1))
 assert.deepEqual((await person('/api/state')).preferences.order,[])
 await rank({work:[]})
 assert.deepEqual(await getRanks(),{media:remaining})
 await rank({media:[]})
 assert.equal(await getRanks(),undefined)
 await save('users',u)
 console.log('PASS  default and personal orders, membership validation, hidden positions, per-group reset and removal')
 console.log('PASS  multiple categories, de-duplication, private categories, guest filtering, reassignments and removal')
 await person('/api/password',{currentPassword:pass,newPassword:'weak'},'POST',400)
 await person('/api/preferences',{theme:'day',order:['music'],icons:{},layout:'rows'},'PUT',403,{'X-Portal':''})
 console.log('PASS  two groups, strict merge, CAPTCHA challenge, per-user, per-app exceptions, administrative and CSRF checks')
 const form=new FormData()
 form.set('file',new Blob([Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=','base64')],{type:'image/png'}),'p.png')
 form.set('kind','background')
 const {url}=await person('/api/uploads',form)
 const preferences={background:url,theme:'day',layout:'rows',icons:{files:'book'},order:['files','jellyfin']}
 for(const backgroundMode of ['cover','contain','stretch','tile','center']){
  await person('/api/preferences',{...preferences,backgroundMode},'PUT')
  assert.equal((await person('/api/state')).preferences.backgroundMode,backgroundMode)
 }
 await person('/api/preferences',{...preferences,backgroundMode:'invalid'},'PUT',400)
 assert.equal((await person('/api/state')).preferences.backgroundMode,'center')
 await person('/api/preferences',{...preferences,backgroundMode:''},'PUT')
 assert.deepEqual((await person('/api/state')).preferences,preferences)
 preferences.backgroundMode='tile'
 await person('/api/preferences',preferences,'PUT')
 assert.deepEqual((await person('/api/state')).preferences,preferences)
 const adminPrefs=(await admin('/api/state')).preferences
 assert.notEqual(adminPrefs.theme,'day')
 assert.equal(adminPrefs.backgroundMode,undefined)
 console.log('PASS  all personal wallpaper modes, reset, invalid values and account isolation')
 const fileentry=(await state()).apps.find(a=>a.id==='files')
 for(const route of ['https://files.example.com/','https://home.example.com/files/','https://home.example.com:8443/']){
  await save('apps',{...fileentry,url:route})
  const templates=await admin('/api/admin/proxy/files')
  for(const which of ['nginx','npm'])assert.ok(templates[which].includes('auth_request ')&&templates[which].includes('X-Remote-User'))
 }
 const host={'X-Forwarded-Host':'home.example.com:8443','X-Forwarded-Proto':'https'}
 const check=status=>person('/proxy/check/files',null,'GET',status,host)
 await check(401)
 const link=await person('/proxy/start/files',null,'GET',302,{...host,'X-Original-URI':'/photos/?view=all'})
 assert.ok(link.startsWith(base+'/proxy/login/files?'))
 const cb=await person(link,null,'GET',302)
 const path=new URL(cb)
 const ret=await person('/proxy/callback/files'+path.search,null,'GET',302,host)
 assert.equal(ret,'https://home.example.com:8443/photos/?view=all')
 await person('/proxy/callback/files'+path.search,null,'GET',403,host)
 await check(204)
 await save('apps',{...fileentry,url:'https://home.example.com:8443/',categoryIds:['work','media']})
 const both=[rule('media',true,false,'category'),rule('work',false,true,'category')]
 await save('users',{...u,rules:both})
 const denied=(await preview()).find(a=>a.appId==='files')
 assert.deepEqual(denied.visibleCategoryIds,['media'])
 assert.equal(denied.access,false)
 await check(403)
 await save('users',{...u,rules:[...both,rule('files',null,true)]})
 await check(204)
 await save('users',{...u,rules:[rule('files',true,false)]})
 await check(403)
 await save('users',u)
 await check(204)
 await person('/api/logout',{})
 await check(401)
 await save('users',{...u,expiresOn:'2000-01-01'})
 await person('/api/login',input,'POST',401)
 await save('users',u)
 console.log('PASS  uploads, preferences, six templates, application callback, ticket replay, ACL revocation, logout and expiry')

 // Reusing a login name must not link the old profile, permissions or session.
 const old=client(),replacement=client()
 const reused={username:'ReusedName',password:pass}
 await admin('/api/admin/users',{...reused,enabled:true,isAdmin:true,groupIds:['family'],rules:[rule('files',true,false)]})
 await old('/api/login',reused)
 await old('/api/preferences',preferences,'PUT')
 const beforeDelete=await old('/api/state')
 assert.ok(beforeDelete.user.isAdmin)
 assert.equal(beforeDelete.apps.find(a=>a.id==='files').canAccess,false)
 assert.deepEqual(beforeDelete.preferences,preferences)
 await admin('/api/admin/users/'+beforeDelete.user.id,null,'DELETE')
 const newLogin={username:reused.username,password:'Replacement-'+randomUUID()}
 await admin('/api/admin/users',{...newLogin,enabled:true})
 await old('/api/admin/state',undefined,'GET',401)
 assert.equal((await old('/api/state')).user,null)
 await replacement('/api/login',reused,'POST',401)
 await replacement('/api/login',newLogin)
 const rebuilt=await replacement('/api/state')
 assert.notEqual(rebuilt.user.id,beforeDelete.user.id)
 assert.equal(rebuilt.user.isAdmin,false)
 assert.deepEqual(rebuilt.preferences,blank.preferences)
 assert.equal(rebuilt.apps.find(a=>a.id==='files').canAccess,true)
 const fresh=(await state()).users.find(x=>x.id===rebuilt.user.id)
 assert.deepEqual(fresh.groupIds,[])
 assert.deepEqual(fresh.rules,[])
 console.log('PASS  same-name user recreation isolates sessions, credentials, roles, grants and preferences')

 await person('/api/login',input)
 const beforeBackup=await person('/api/state')
 const currentMedia=beforeBackup.apps.filter(a=>a.categoryIds.includes('media')).map(a=>a.id)
 assert.ok(currentMedia.includes('files'))
 await person('/api/preferences',{...preferences,categoryOrders:{media:remaining}},'PUT',400)
 preferences.categoryOrders={media:currentMedia.reverse()}
 await person('/api/preferences',preferences,'PUT')
 // Change both databases immediately before taking a cold backup. This app
 // can be reached only by the final group grant, not the catalog defaults.
 const issuer='portal.example.test'
 const forwarded={'X-Forwarded-Host':issuer,'X-Forwarded-Proto':'https'}
 const siteUpdate={...initial.site,publicUrl:'https://'+issuer,loginBackground:url,homeBackground:url,
  loginBackgroundMode:'stretch',homeBackgroundMode:'contain'}
 await admin('/api/admin/site',siteUpdate,'PUT')
 const guestSite=(await anon('/api/state')).site
 assert.equal(guestSite.homeBackgroundMode,siteUpdate.homeBackgroundMode)
 assert.equal(guestSite.loginBackgroundMode,siteUpdate.loginBackgroundMode)
 const app={id:'archive',categoryIds:['media','work'],name:'档案馆',mode:'oidc',icon:'book',
   url:'https://archive.example.test/',visible:false,guest:false,remark:'档案馆\n每周维护'}
 await admin('/api/admin/apps',app)
 const registration={clientId:'archive-web',name:'Archive',appId:app.id,
   redirectUris:[app.url+'callback'],enabled:true,requirePkce:false}
 const {secret}=await admin('/api/admin/clients',registration)
 const current=(await state()).groups.find(g=>g.id===family.id)
 const revised={...current,minLength:13,rules:[...current.rules,rule(app.id,true,true)]}
 assert.equal((await preview()).find(a=>a.appId===app.id).access,false)
 await save('groups',revised)
 assert.equal((await preview()).find(a=>a.appId===app.id).access,true)
 const jwks=()=>anon('/connect/jwks',undefined,'GET',200,forwarded)
 const published=await jwks()
 assert.ok(published.keys.length)
 await stop()
 const keyFiles=await readdir(join(first,'keys'))
 const signing=await readFile(join(first,'keys','oidc-signing.pfx'))
 assert.ok(signing.length>0)
 const restored=join(work,'new','config')
 await cp(first,restored,{recursive:true})
 const runtime=join(work,'new','runtime')
 await assert.rejects(access(runtime),{code:'ENOENT'})
 await start('new')
 for(const name of ['cache','logs','temp'])await access(join(runtime,name))
 const after=client()
 await after('/api/login',input)
 const copy=await after('/api/state')
 assert.equal(copy.user.id,u.id)
 assert.equal(copy.user.effective.minLength,13)
 assert.deepEqual(copy.preferences,preferences)
 assert.deepEqual(copy.site,guestSite)
 assert.deepEqual(defaultFor(copy,'media'),remaining)
 assert.equal((await admin('/api/state')).preferences.categoryOrders,undefined,'flat order was migrated twice')
 assert.deepEqual((await readdir(join(restored,'keys'))).sort(),keyFiles.sort())
 assert.ok(signing.equals(await readFile(join(restored,'keys','oidc-signing.pfx'))),'signing certificate changed')
 assert.deepEqual(await jwks(),published)
 assert.equal((await fetch(base+url)).status,200)
 assert.ok(copy.apps.find(a=>a.id==='files').canAccess)
 assert.ok(copy.apps.find(a=>a.id===app.id).canAccess)
 const restoredState=await state()
 assert.deepEqual(restoredState.site,siteUpdate)
 assert.deepEqual(restoredState.groups.find(g=>g.id===family.id),revised)
 assert.equal(restoredState.apps.find(a=>a.id===app.id).url,app.url)
 assert.equal(restoredState.apps.find(a=>a.id===app.id).remark,app.remark)
 assert.deepEqual(restoredState.apps.find(a=>a.id===app.id).categoryIds,app.categoryIds)
 assert.deepEqual(await admin('/api/admin/clients'),[registration])

 // Exercise the restored client with its original secret and compare the
 // returned subject to the pre-migration user ID. No third-party host is contacted.
 const auth={client_id:registration.clientId,redirect_uri:registration.redirectUris[0],
   scope:'openid profile',response_type:'code',state:randomUUID()}
 const accessConflict=[rule('work',false,false,'category'),rule('media',true,true,'category')]
 await save('users',{...u,rules:accessConflict})
 const denial=await after('/connect/authorize?'+new URLSearchParams(auth),null,'GET',302,forwarded)
 assert.equal(new URL(denial).searchParams.get('error'),'access_denied')
 await save('users',u)
 const location=await after('/connect/authorize?'+new URLSearchParams(auth),null,'GET',302,forwarded)
 const callback=new URL(location)
 assert.equal(callback.origin+callback.pathname,auth.redirect_uri)
 assert.equal(callback.searchParams.get('state'),auth.state)
 const code=callback.searchParams.get('code')
 assert.ok(code)
 const body=new URLSearchParams({grant_type:'authorization_code',code,client_id:auth.client_id,
   client_secret:secret,redirect_uri:auth.redirect_uri})
 const tokens=await anon('/connect/token',body,'POST',200,forwarded)
 assert.ok(tokens.id_token&&tokens.access_token)
 const info=await anon('/connect/userinfo',null,'GET',200,{...forwarded,Authorization:'Bearer '+tokens.access_token})
 assert.equal(info.sub,u.id)
 console.log('PASS  migration without runtime preserves both databases, updated group ACL, profile, images, signing keys and working OIDC binding')

 await admin('/api/admin/apps/'+app.id,null,'DELETE')
 await admin('/api/admin/apps',app)
 assert.deepEqual(await admin('/api/admin/clients'),[])
 assert.equal((await preview()).find(a=>a.appId===app.id).access,false)
 console.log('PASS  recreating an app with the same ID does not restore old group grants or clients')
 if(originalDll!==dll){
  await stop()
  await start('rollback',originalDll)
  const previous=client()
  await previous('/api/login',{username:chief.username,password:pass})
  const backup=await previous('/api/state')
  assert.equal(backup.site.homeBackgroundMode,initial.site.homeBackgroundMode)
  assert.equal(Array.isArray(defaultFor(backup,'media')),grouped)
  assert.equal(backup.preferences.icons.music,'book')
  assert.equal((await fetch(base+backup.preferences.background)).status,200)
  console.log('PASS  rollback using original program and pre-upgrade config backup')
 }
 console.log(calls+' HTTP expectations passed')
}catch(e){
 console.error(log);throw e
}finally{
 await stop()
 await rm(work,{recursive:true,force:true,maxRetries:3})
}
