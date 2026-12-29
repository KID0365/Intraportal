// Node 20+ and a built Portal.dll. This uses a private loopback-only instance
// and simulates the trusted proxy's external HTTPS scheme and hostname.
// Starts at the root, then moves the same instance under /portal on restart.
// Pass a mount path after the DLL to exercise that path first and the root last.
import assert from 'node:assert/strict'
import {spawn} from 'node:child_process'
import {once} from 'node:events'
import {createPublicKey, verify, randomBytes, createHash} from 'node:crypto'
import {mkdir, mkdtemp, rm, writeFile} from 'node:fs/promises'
import {resolve, join} from 'node:path'
import {tmpdir} from 'node:os'
import {setTimeout as delay} from 'node:timers/promises'

const dll = resolve(process.argv[2] || 'src/Portal/bin/Debug/net10.0/Portal.dll')
const cwd = await mkdtemp(join(tmpdir(), 'portal-sso-'))
const configDir = join(cwd,'config')
const random = () => randomBytes(32).toString('base64url')
const setup = random()
let password = random() + 'A1'
const host = 'portal.example.test:8443'
const origin = 'https://' + host
const config = {token:setup,username:'admin',password,site:{publicUrl:origin},examples:true}
const callback = 'https://files.example.test:9443/quantum/oidc/callback'
const sibling = origin+'/files/oidc/callback'
const client = {clientId:'test-quantum',appId:'quantum',name:'家庭空间',redirectUris:[callback,sibling],requirePkce:true,enabled:true}
const clients = '/api/admin/clients', single = clients + '/' + client.clientId
let server, endpoint, output = '', cookie = '', baseURL = ''
async function start(mount) {
  baseURL = mount
  await mkdir(configDir,{recursive:true})
  await writeFile(join(configDir,'settings.json'),JSON.stringify({
    baseURL, PORTAL_TRUSTED_PROXIES:'127.0.0.1', ASPNETCORE_HTTP_PORTS:'8080', logLevel:'Information'
  }))
  endpoint = ''
  server = spawn(process.env.DOTNET_HOST_PATH || 'dotnet', [dll,'--urls','http://127.0.0.1:0'],{
    cwd, windowsHide:true, stdio:['ignore','pipe','pipe'],
    env:{...process.env,ASPNETCORE_ENVIRONMENT:'Production',PORTAL_CONFIG:configDir,
      PORTAL_RUNTIME:join(cwd,'runtime'),PORTAL_SETUP_TOKEN:setup}
  })
  server.on('error',err=>{ output += err.message })
  server.stdout.on('data',data=>{
    output += data
    if(!endpoint) endpoint = /http:\/\/127\.0\.0\.1:\d+/.exec(output)?.[0]
  })
  server.stderr.on('data',data=>{output+=data})
  for(let i=0; i<200 && !endpoint && server.exitCode===null; i++)await delay(100)
  assert(endpoint,'Portal failed to start')
}
async function stop() {
  if(server?.exitCode===null && server?.signalCode===null){
    const closed = once(server,'exit')
    server.kill()
    await closed
  }
  output = ''
}

async function request(path,{method,body,auth=cookie,scheme='https',hostname=host,headers={},status=200}={}){
  const form = body instanceof URLSearchParams
  const response=await fetch(endpoint+baseURL+path,{
    method:method || (body?'POST':'GET'),redirect:'manual',
    headers:{'X-Forwarded-Proto':scheme,'X-Forwarded-Host':hostname,'X-Portal':'1',
      ...(auth?{Cookie:auth}:{}),...(!form && body?{'Content-Type':'application/json'}:{}),...headers},
    body:form?body:body?JSON.stringify(body):undefined
  })
  const text=await response.text()
  assert.equal(response.status,status,path.split('?')[0]+' expected '+status+', received '+response.status+' '+text.slice(0,160))
  return {location:response.headers.get('location'),cookie:response.headers.get('set-cookie')?.split(';')[0],
    data:text && response.headers.get('content-type')?.includes('json')?JSON.parse(text):text}
}
const authorizePath = '/connect/authorize?'
const verifier = random()
const params = {
  client_id:client.clientId,scope:'openid profile email groups',response_type:'code',state:random(),nonce:random(),
  redirect_uri:callback,code_challenge_method:'S256',code_challenge:createHash('sha256').update(verifier).digest('base64url')
}
async function authorize(opts={},more={}) {
  const path=opts.body?'/connect/authorize':authorizePath+new URLSearchParams({...params,...more})
  const {location} = await request(path,{status:302,...opts})
  return new URL(location,origin)
}
async function code(values={}) {
  const back = await authorize({},values)
  assert.equal(back.origin+back.pathname,callback)
  assert.equal(back.searchParams.get('state'),params.state)
  assert(back.searchParams.has('code'),back.searchParams.get('error_description')||'expected code')
  return back.searchParams.get('code')
}
async function exchange(code, secret,status=200,key=verifier) {
  const body=new URLSearchParams({grant_type:'authorization_code',redirect_uri:callback,code})
  if (key) body.set('code_verifier',key)
  const authorization='Basic '+Buffer.from(client.clientId+':'+secret).toString('base64')
  return (await request('/connect/token',{body,headers:{authorization},auth:null,status})).data
}
async function info(access,status=200){
  return (await request('/connect/userinfo',{auth:null,headers:{authorization:'Bearer '+access},status})).data
}

const discovery='/.well-known/openid-configuration'
async function discover() {
  const {data}=await request(discovery)
  assert.equal(data.issuer,origin+(baseURL||'/'))
  for (const [key,path] of Object.entries({
    authorization_endpoint:'authorize',token_endpoint:'token',userinfo_endpoint:'userinfo',
    revocation_endpoint:'revoke',jwks_uri:'jwks'
  })) assert.equal(data[key],origin+baseURL+'/connect/'+path)
  return data
}

async function checkLogin() {
  const login=await authorize({auth:null})
  assert.equal(login.origin+login.pathname,origin+baseURL+'/login')
  const target=new URL(login.searchParams.get('returnUrl'),origin)
  assert.equal(target.origin+target.pathname,origin+baseURL+'/connect/authorize')
  assert.equal(target.searchParams.get('state'),params.state)
  assert.equal(target.searchParams.get('redirect_uri'),callback)
  // Simulate completing sign-in and following the exact browser return URL.
  const {location}=await request(target.pathname.slice(baseURL.length)+target.search,{status:302})
  const back=new URL(location)
  assert.equal(back.origin+back.pathname,callback)
  assert.equal(back.searchParams.get('state'),params.state)
  assert(back.searchParams.has('code'))
  const sameHost=await authorize({},{redirect_uri:sibling})
  assert.equal(sameHost.origin+sameHost.pathname,sibling)
  assert(sameHost.searchParams.has('code'))

  const forced=await authorize({body:new URLSearchParams({...params,prompt:'login',max_age:0})})
  assert.equal(forced.pathname,baseURL+'/login')
  const follow=new URL(forced.searchParams.get('returnUrl'),origin)
  assert.equal(follow.pathname,baseURL+'/connect/authorize')
  assert.equal(follow.searchParams.get('redirect_uri'),callback)
  assert.equal(follow.searchParams.has('prompt'),false)
  assert.equal(follow.searchParams.has('max_age'),false)
}

try{
  await start((process.argv[3]||'').replace(/\/$/,''))
  cookie=(await request('/api/setup',{body:config})).cookie
  await request(discovery,{scheme:'http',status:400})
  await request(discovery,{hostname:'wrong.example.test',status:400})
  await request(discovery,{hostname:'portal.example.test',status:400})
  const metadata=await discover()
  const {data:{keys}}=await request('/connect/jwks')
  assert(keys.length>0)
  console.log('PASS issuer, trusted HTTPS, discovery and JWKS')
  await request(clients,{body:{...client,redirectUris:['http://files.example.test/callback']},status:400})
  await request(clients,{body:{...client,clientId:'..'},status:400})
  await request(clients,{auth:null,status:401})
  const {data:{secret}}=await request(clients,{body:client})
  assert(secret)
  const list=(await request(clients)).data
  assert.equal(list[0].secret,undefined)
  assert.equal(list[0].appId,client.appId)
  await checkLogin()
  assert.equal((await authorize({auth:null},{prompt:'none'})).searchParams.get('error'),'login_required')
  await authorize({status:400},{redirect_uri:callback+'/other'})
  const noPkce = {...params}
  delete noPkce.code_challenge_method
  delete noPkce.code_challenge
  const missing = await fetch(endpoint+baseURL+authorizePath+new URLSearchParams(noPkce),{
    redirect:'manual',headers:{'X-Forwarded-Host':host,'X-Forwarded-Proto':'https',Cookie:cookie}
  })
  assert(missing.status===400 || (missing.status===302 && new URL(missing.headers.get('location')).searchParams.has('error')))
  assert.equal((await exchange(await code(),secret,400,random())).error,'invalid_grant')
  console.log('PASS client registration, callback, prompt and PKCE requirements')
  const code1=await code()
  const grant=await exchange(code1,secret)
  const [header,payload,signature]=grant.id_token.split('.')
  const decode=value=>JSON.parse(Buffer.from(value,'base64url'))
  const claims=decode(payload)
  const jwk=keys.find(x=>x.kid===decode(header).kid)
  assert(verify('RSA-SHA256',Buffer.from(header+'.'+payload),createPublicKey({key:jwk,format:'jwk'}),Buffer.from(signature,'base64url')))
  assert.equal(claims.nonce,params.nonce)
  assert.equal(claims.iss,metadata.issuer)
  assert.equal(claims.aud,client.clientId)
  assert.equal(typeof claims.auth_time,'number')
  assert.deepEqual(claims.groups,[])
  assert.equal(claims.preferred_username,'admin')
  assert.equal(claims.email,undefined)
  const profile=await info(grant.access_token)
  assert.equal(profile.sub,claims.sub)
  assert.equal(profile.preferred_username,'admin')
  assert.equal(profile.email,undefined)
  assert.equal((await exchange(code1,secret,400)).error,'invalid_grant')
  console.log('PASS authorization code, nonce, ID token signature, email-free profile, userinfo, code replay')
  const pending=await code()
  const {data:{users:[user]}}=await request('/api/admin/state')
  const userPath='/api/admin/users/'+user.id
  await request(userPath,{method:'PUT',body:{...user,rules:[{target:'app',targetId:client.appId,visible:true,access:false}]}})
  assert.equal((await authorize()).searchParams.get('error'),'access_denied')
  assert.equal((await exchange(pending,secret,400)).error,'invalid_grant')
  await request(userPath,{method:'PUT',body:user})
  await request(single,{method:'PUT',body:{...client,name:'renamed'}})
  assert((await exchange(await code(),secret)).access_token)
  const {data:{secret:updated}}=await request(single+'/rotate',{method:'POST'})
  assert.notEqual(updated,secret)
  assert.equal((await exchange(await code(),secret,401)).error,'invalid_client')
  const token=(await exchange(await code(),updated)).access_token
  await request('/connect/revoke',{body:new URLSearchParams({client_id:client.clientId,client_secret:updated,token}),auth:null})
  await info(token,401)
  console.log('PASS ACL recheck, update, secret rotation and revocation')
  await request(userPath,{method:'PUT',body:{...user,email:'admin@example.test',groupIds:['family']}})
  const grouped=await exchange(await code(),updated)
  const groupClaims=decode(grouped.id_token.split('.')[1])
  const groupProfile=await info(grouped.access_token)
  assert.equal(groupClaims.email,'admin@example.test')
  assert.deepEqual(groupClaims.groups,['家庭组'])
  assert.deepEqual(groupProfile.groups,groupClaims.groups)
  const minimal=await exchange(await code({scope:'openid'}),updated)
  assert.deepEqual(await info(minimal.access_token),{sub:claims.sub})
  const oldCode=await code()
  const newer=random()+'Aa1'
  cookie=(await request('/api/password',{body:{currentPassword:password,newPassword:newer}})).cookie
  password=newer
  await info(grouped.access_token,401)
  assert.equal((await exchange(oldCode,updated,400)).error,'invalid_grant')
  console.log('PASS group and email claims, restricted scopes, user revocation')
  await request(single,{method:'PUT',body:{...client,requirePkce:false}})
  const back=await request(authorizePath+new URLSearchParams(noPkce),{status:302})
  const optional=await exchange(new URL(back.location).searchParams.get('code'),updated,200,null)
  assert.equal((await info(optional.access_token)).sub,claims.sub)
  await request(single,{method:'PUT',body:{...client,enabled:false}})
  await info(optional.access_token,401)
  const disabled=await request(authorizePath+new URLSearchParams(params),{status:400})
  assert.match(disabled.data,/unauthorized_client/)
  await request(single,{method:'PUT',body:client})
  console.log('PASS optional PKCE and client deactivation')
  for(let i=0;i<30 && !output.includes('OIDC access_denied');i++)await delay(50)
  assert.ok(output.includes('OIDC access_denied'),'HTTP 302 authorization denial must appear in the console')
  assert.ok(![password,secret,updated,optional.access_token,setup].some(value=>output.includes(value)),'secret in console logs')
  await stop()
  await start(baseURL?'':'/portal')
  const moved=await discover()
  cookie=(await request('/api/login',{body:{username:'admin',password},auth:null})).cookie
  await checkLogin()
  assert.equal((await request('/connect/jwks')).data.keys[0].kid,keys[0].kid)
  const movedGrant=await exchange(await code(),updated)
  assert.equal(decode(movedGrant.id_token.split('.')[1]).iss,moved.issuer)
  assert.equal((await info(movedGrant.access_token)).sub,claims.sub)
  console.log('PASS mount change, HTTPS discovery, login return, client callback, ID token issuer and userinfo')
  await request(single,{method:'DELETE'})
  assert.deepEqual((await request(clients)).data,[])
  await request(clients,{body:client})
  await request('/api/admin/apps/'+client.appId,{method:'DELETE'})
  assert.deepEqual((await request(clients)).data,[])
  console.log('PASS stable subject and signing key after restart, client and application deletion')
  const renamed='portal-two.example.test'
  await request('/api/admin/site',{method:'PUT',body:{publicUrl:'https://'+renamed}})
  await request(discovery,{status:400})
  const current=await request(discovery,{hostname:renamed+':443'})
  assert.equal(current.data.issuer,'https://'+renamed+(baseURL||'/'))
  await request('/api/admin/site',{method:'PUT',body:{publicUrl:'http://'+renamed}})
  await request(discovery,{hostname:renamed,status:400})
  console.log('PASS live issuer change, canonical HTTPS port, HTTP-only site rejection')
} catch(err){
  console.error(output.split(/\r?\n/).filter(x=>/fail:|exception|^ +at Intraportal/i.test(x)).slice(-12).join('\n'))
  throw err
} finally{
  await stop()
  await rm(cwd,{recursive:true,force:true})
}
