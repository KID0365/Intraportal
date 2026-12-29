// Requires dotnet, nginx with auth_request and openssl. Only listens on loopback.
// node tests/nginx.mjs path/to/Portal.dll [path/to/nginx] [path/to/filebrowser]
// Defaults to /portal/ and /files/ on one origin. With File Browser the app uses
// a separate port and the portal root. PORTAL_TEST_BASE overrides the portal mount.
import { spawn,execFileSync } from 'node:child_process'
import { createServer } from 'node:http'
import { request } from 'node:https'
import { once } from 'node:events'
import { mkdir,mkdtemp,readFile,writeFile,rm } from 'node:fs/promises'
import { resolve,join } from 'node:path'
import { randomUUID } from 'node:crypto'
import { setTimeout as delay } from 'node:timers/promises'
import assert from 'node:assert/strict'

const dll=resolve(process.argv[2]||'src/Portal/bin/Debug/net10.0/Portal.dll')
const nginx=process.argv[3]?resolve(process.argv[3]):'nginx'
const fb=process.argv[4]&&resolve(process.argv[4])
const baseURL=process.env.PORTAL_TEST_BASE??(fb?'':'/portal')
const shared=!!baseURL&&!fb
const appPath=shared?'/files/':'/'
const portalTemplate=await readFile('deploy/portal.nginx.conf','utf8')
await mkdir('.work',{recursive:true})
const cwd=await mkdtemp(resolve('.work/ngx-'))
for(const dir of ['temp','logs','files','config'])await mkdir(join(cwd,dir))
const children=[],run={cwd,windowsHide:true,timeout:30000,stdio:'pipe'}
let log='',cert
function start(exe,args,env={}) {
 const child=spawn(exe,args,{cwd,windowsHide:true,env:{...process.env,...env}})
 children.push(child)
 for(const s of [child.stdout,child.stderr])s.on('data',x=>log=(log+x).slice(-2200))
 child.on('error',e=>log+=e.message)
}
async function port(){
 const s=createServer().listen(0,'127.0.0.1')
 await once(s,'listening')
 const p=s.address().port
 s.close()
 await once(s,'close')
 return p
}
async function ready(fn) {
 for(let i=0;i<100;i++){
  if(children.some(c=>c.exitCode!==null || !c.pid))break
  try{if(await fn())return}catch(e){if(i===99)throw e}
  await delay(100)
 }
 throw Error('Local service did not start')
}
const api='http://127.0.0.1:'+await port()
const home='https://127.0.0.1:'+await port()
const files=shared?home:'https://127.0.0.1:'+await port()
const service=await port()
const upstream='http://127.0.0.1:'+service
const token=randomUUID(),password='A1-'+randomUUID()
const cookies=new Map()
function keep(values){
 for(const v of values||[]){
  const pair=v.split(';')[0],at=pair.indexOf('=')
  const path=/;\s*path=([^;]+)/i.exec(v)?.[1]||'/'
  const name=pair.slice(0,at),value=pair.slice(at+1)
  if(value)cookies.set(name,{path,value})
  else cookies.delete(name)
 }
}
const cookie=path=>[...cookies].filter(([,c])=>path===c.path||path.startsWith(c.path.replace(/\/$/,'')+'/'))
 .map(([k,c])=>k+'='+c.value).join('; ')
async function admin(path,body,method='GET'){
 const target=baseURL+'/api/'+path
 const r=await fetch(api+target,{method,headers:{cookie:cookie(target),'X-Portal':'1','Content-Type':'application/json'},body:body?JSON.stringify(body):undefined})
 keep(r.headers.getSetCookie())
 const result=await r.json()
 assert.equal(r.status,200,result.error)
 return result
}
async function https(url,status=200,method='GET'){
 return new Promise((ok,fail)=>{
  const req=request(url,{method,ca:cert,agent:false,timeout:8000,headers:{cookie:cookie(new URL(url).pathname),'X-Remote-User':'stranger'}},r=>{
   keep(r.headers['set-cookie'])
   let body=''
   r.on('data',chunk=>body+=chunk)
   r.on('end',()=>{
    if(status!==r.statusCode)return fail(Error(new URL(url).pathname+' got '+r.statusCode+', expected '+status+' '+body.slice(0,80)))
    ok(status===302||status===308?r.headers.location:body)
   })
  })
  req.once('timeout',()=>req.destroy(Error('timeout')))
  req.on('error',fail)
  req.end()
 })
}
let echo
try{
 await writeFile(join(cwd,'cert.conf'),'[req]\ndistinguished_name=subject\n[subject]\n')
 execFileSync(process.env.OPENSSL||'openssl',['req','-config','cert.conf','-x509','-newkey','rsa:2048','-nodes','-days','1','-subj','/CN=127.0.0.1','-addext','subjectAltName=IP:127.0.0.1','-keyout','privkey.pem','-out','fullchain.pem'],run)
 cert=await readFile(join(cwd,'fullchain.pem'))
 if(fb){
  const cli=(...args)=>execFileSync(fb,['-d','fb.db',...args],run)
  cli('config','init','--address','127.0.0.1','--port',String(service),'--root',join(cwd,'files'))
  cli('config','set','--auth.method=proxy','--auth.header=X-Remote-User')
  cli('users','add','portal_user','Az1!'+randomUUID())
  start(fb,['-d','fb.db'])
  await ready(async()=> (await fetch(upstream)).status===200)
 }else{
  echo=createServer((req,res)=>res.end(JSON.stringify({user:req.headers['x-remote-user'],cookie:req.headers.cookie,path:req.url})))
  echo.listen(service,'127.0.0.1')
  await once(echo,'listening')
 }
 await writeFile(join(cwd,'config','settings.json'),JSON.stringify({baseURL,PORTAL_TRUSTED_PROXIES:'127.0.0.1',logLevel:'Error'}))
 start('dotnet',[dll,'--urls',api],{PORTAL_CONFIG:join(cwd,'config'),PORTAL_RUNTIME:join(cwd,'runtime'),PORTAL_SETUP_TOKEN:token})
 await ready(async()=> (await fetch(api+baseURL+'/health')).ok)
 await admin('setup',{username:'portal_user',password,token,examples:true,site:{publicUrl:home,proxyUrl:api}},'POST')
 const {users:[user],apps}=await admin('admin/state')
 const file=apps.find(a=>a.id==='files')
 file.upstreamUrl=upstream
 const args=['-p',cwd.replaceAll('\\','/')+'/','-c','test.conf']
 const certPath=cwd.replaceAll('\\','/')+'/'
 for(const url of ['https://files.example.com/','https://home.example.com/files/',files+appPath]){
  file.url=url
  await admin('admin/apps/files',file,'PUT')
  const {nginx:raw,npm}=await admin('admin/proxy/files')
  const snippet=new URL(url).port?npm:'server {\nlisten 9443;\n'+npm+'\n}'
  for(const template of [raw,snippet]){
   for(const endpoint of ['check','start','callback'])assert.ok(template.includes('proxy_pass '+api+baseURL+'/proxy/'+endpoint+'/files;'))
   assert.ok(template.includes('location = /_intra/files/callback {'))
   const trial=template.replaceAll('/etc/nginx/certs/',certPath)
    .replace(/listen (\d+)/g,'listen 127.0.0.1:$1')
   await writeFile(join(cwd,'test.conf'),'events {}\nhttp {\n'+trial+'\n}\n')
   execFileSync(nginx,[...args,'-t'],run)
  }
 }
 console.log('PASS  nginx -t on three native configurations and three NPM snippets in a server/http context')
 const template=(await admin('admin/proxy/files')).nginx
 const host=new URL(home)
 const location=baseURL?'location = '+baseURL+' { return 308 '+baseURL+'/$is_args$args; }\n    location ^~ '+baseURL+'/ {':'location / {'
 const portal=portalTemplate.slice(portalTemplate.lastIndexOf('server {'))
   .replace('location / {',location)
   .replaceAll('portal.example.com',host.host).replace('server_name '+host.host,'server_name '+host.hostname)
   .replace('listen 443 ssl','listen '+host.host+' ssl').replace('http://127.0.0.1:8080',api)
 const server=template.replace('listen '+new URL(files).port,'listen '+new URL(files).host)
 const sites=shared?portal.slice(0,portal.lastIndexOf('}'))+server.slice(server.indexOf('location = /_intra/')):portal+'\n'+server
 const conf=('daemon off;\nmaster_process off;\nworker_processes 1;\nevents { worker_connections 64; }\nhttp {\n'+sites+'\n}\n')
   .replaceAll('/etc/nginx/certs/',cwd.replaceAll('\\','/')+'/')
 await writeFile(join(cwd,'test.conf'),conf)
 execFileSync(nginx,[...args,'-t'],run)
 start(nginx,args)
 await ready(async()=>!!(await https(home+baseURL+'/health')))
 if(baseURL)assert.equal(await https(home+baseURL+'?view=all',308),home+baseURL+'/?view=all')
 const info=JSON.parse(await https(home+baseURL+'/.well-known/openid-configuration'))
 assert.equal(info.issuer,home+(baseURL||'/'))
 console.log('PASS  nginx -t, local TLS, real Nginx portal and OIDC discovery')
 const original=files+appPath+'?folder=A%20B&mode=test'
 await admin('logout',{},'POST')
 const login=await https(original,302)
 assert.ok(login.startsWith(home+baseURL+'/proxy/login/files?'))
 assert.equal(cookies.get('intra.flow.files').path,'/_intra/files/callback')
 const challenge=new URL(await https(login,302),home)
 assert.equal(challenge.origin+challenge.pathname,home+baseURL+'/login')
 assert.ok(challenge.searchParams.get('returnUrl')===login.slice(home.length))
 await admin('login',{username:'portal_user',password},'POST')
 if(shared)assert.ok(!cookie(appPath).includes('intra.session'))
 const callback=await https(login,302)
 assert.ok(callback.startsWith(files+'/_intra/files/callback?ticket='))
 assert.equal(await https(callback,302),original)
 assert.equal(cookies.get('intra.app.files').path,appPath)
 assert.ok(!cookies.has('intra.flow.files'))
 cookies.set('upstream',{path:appPath,value:'on'})
 if(fb){
  const response=await https(files+'/api/login',200,'POST')
  const identity=JSON.parse(Buffer.from(response.split('.')[1],'base64url')).user
  assert.equal(identity.username,'portal_user')
  console.log('PASS  File Browser proxy login returned the portal identity')
 }else{
  const seen=JSON.parse(await https(original))
  assert.deepEqual(seen,{user:'portal_user',cookie:'upstream=on',path:appPath+'?folder=A%20B&mode=test'})
  console.log('PASS ',shared?'shared-host paths':'cross-port callback','login return URL, original query, server-controlled identity and scoped cookies')
 }
 user.rules=[{target:'app',targetId:'files',access:false}]
 await admin('admin/users/'+user.id,user,'PUT')
 await https(original,403)
 await admin('logout',{},'POST')
 await https(original,302)
 console.log('PASS  immediate denial after ACL update and fresh flow after logout')
}catch(e){
 console.error(log, e.stderr?.toString()||'',(await readFile(join(cwd,'logs/error.log'),'utf8').catch(()=>'' )).slice(-900))
 throw e
}finally{
 for(const c of children.reverse()){
  if(c.pid&&c.exitCode===null&&c.signalCode===null){const p=once(c,'exit');c.kill();await p}
 }
 if(echo)echo.close()
 await rm(cwd,{recursive:true,force:true,maxRetries:4})
}
