// node tests/settings.mjs path/to/Portal.dll [path/to/wwwroot]
// All configuration, ports and credentials belong to this temporary instance.
import assert from 'node:assert/strict'
import {spawn} from 'node:child_process'
import {randomUUID} from 'node:crypto'
import {once} from 'node:events'
import {mkdir, mkdtemp, readFile, rm, writeFile, access} from 'node:fs/promises'
import {createServer} from 'node:net'
import {resolve, join, dirname} from 'node:path'
import {setTimeout as delay} from 'node:timers/promises'

const dll = resolve(process.argv[2] || 'src/Portal/bin/Debug/net10.0/Portal.dll')
const web = resolve(process.argv[3] || join(dirname(dll),'wwwroot'))
await access(dll)
await access(join(web,'index.html'))
await mkdir('.work',{ recursive:true })
const cwd = await mkdtemp(resolve('.work','settings-'))
const settings = join(cwd, 'config', 'settings.json')
const defaults = { PORTAL_TRUSTED_PROXIES:'', ASPNETCORE_HTTP_PORTS:'8080', baseURL:'', logLevel:'close' }
const env = {...process.env, PORTAL_CONFIG:join(cwd,'config'), PORTAL_RUNTIME:join(cwd,'runtime'), PORTAL_WEB:web}
for (const key of ['PORTAL_SETUP_TOKEN','ASPNETCORE_URLS','DOTNET_URLS','ASPNETCORE_HTTP_PORTS','PORTAL_TRUSTED_PROXIES','DOTNET_RUNNING_IN_CONTAINER']) delete env[key]
async function port() {
  const socket = createServer().listen(0, '127.0.0.1')
  await once(socket, 'listening')
  const n = socket.address().port
  socket.close()
  await once(socket, 'close')
  return n
}
let child, output, closed
const origin = port => 'http://127.0.0.1:' + port
const primary = await port()
const host = origin(primary)
const secret = 'Test-' + randomUUID()
function start(extra={}) {
  output = ''
  child = spawn('dotnet', [dll], { cwd, env:{...env, ...extra}, windowsHide:true })
  closed = once(child,'close')
  for(const stream of [child.stdout,child.stderr]) {
    stream.setEncoding('utf8')
    stream.on('data', s => output += s)
  }
}
async function ready(path='') {
  for(let i=0;i<200 && child.exitCode===null;i++) {
    try { if ((await fetch(host+path+'/health')).ok) return } catch {}
    await delay(100)
  }
  throw Error('Portal did not start on the configured path and port')
}
async function stop() {
  if(child?.exitCode===null && child.signalCode===null) child.kill()
  await closed
}
async function get(path, expected, options={}) {
  const r = await fetch(host+path, { redirect:'manual', ...options })
  assert.equal(r.status,expected,path.split('?')[0])
  return r
}
const post = data => ({method:'POST', headers:{'X-Portal':'1','Content-Type':'application/json'}, body:JSON.stringify(data)})
try {
  start({ASPNETCORE_URLS:host})
  await ready()
  assert.deepEqual(JSON.parse(await readFile(settings,'utf8')),defaults)
  const token=(await readFile(join(cwd,'config','setup-token.txt'),'utf8')).trim()
  const login={username:'settings-demo',password:secret}
  const setup=await get('/api/setup',200,post({...login,token,site:{publicUrl:host}}))
  const cookie=setup.headers.get('set-cookie').split(';')[0]
  const categoryIds=async cookie=>(await (await get('/api/admin/state',200,{headers:{cookie}})).json()).categories.map(c=>c.id)
  const order=(await categoryIds(cookie)).reverse()
  assert.ok(order.length>1)
  const reorder=post({order})
  await get('/api/admin/category-order',200,{...reorder,method:'PUT',headers:{...reorder.headers,cookie}})
  await get('/api/admin/state',401)
  await stop()
  assert.equal(output.trim(),'','close must disable request and startup logging')
  console.log('PASS generated defaults and silent startup')

  const secondary=await port()
  const mounted={...defaults,baseURL:'/portal/',logLevel:'Error',ASPNETCORE_HTTP_PORTS:primary+';'+secondary}
  await writeFile(settings,JSON.stringify(mounted))
  start({ASPNETCORE_HTTP_PORTS:'8080'})
  await ready('/portal')
  assert.equal((await fetch(origin(secondary)+'/portal/health')).status,200)
  assert.equal((await get('/portal?x=1',308)).headers.get('location'),'/portal/?x=1')
  for(const path of ['/','/api/state','/health','/portal2/api/state','/Portal/health','/connect/token']) await get(path,404)
  for(const path of ['/portal/','/portal/index.html','/portal/login','/portal/login/']) {
    const html=await (await get(path,200)).text()
    assert.ok(html.includes('<base href="/portal/">'))
    const script=html.match(/src="([^"]+\.js)"/)[1]
    const asset=new URL(script,host+'/portal/').pathname
    assert.ok(asset.startsWith('/portal/assets/'))
    await get(asset,200)
    await get(asset.slice('/portal'.length),404)
  }
  await get('/portal/api/admin/state',401,{headers:{cookie}})
  await get('/portal/api/logout',403,{method:'POST'})
  await get('/portal/api/login',401,post({...login,password:'wrong-'+secret}))
  await get('/portal/.well-known/openid-configuration?ticket='+secret,400)
  const response=await get('/portal/api/login',200,post(login))
  const session=response.headers.get('set-cookie')
  assert.match(session,/;\s*path=\/portal;/i)
  const headers={cookie:session.split(';')[0]+'; '+cookie, 'X-Portal':'1'}
  const restored=await (await get('/portal/api/admin/state',200,{headers})).json()
  assert.deepEqual(restored.categories.map(c=>c.id),order)
  const file = new FormData()
  file.set('file',new Blob([Uint8Array.from([137,80,78,71,13,10,26,10,1,2,3,4,5])]),'icon.png')
  const {url}=await (await get('/portal/api/uploads',200,{method:'POST',headers,body:file})).json()
  assert.match(url,/^\/uploads\//)
  await get('/portal'+url,200)
  await get(url,404)
  await stop()
  assert.deepEqual(JSON.parse(await readFile(settings,'utf8')),mounted)
  for (const text of ['HTTP 404','baseURL','HTTP 403','X-Portal','HTTP 401','/portal/api/login','OIDC']) assert.ok(output.includes(text),'missing diagnostic '+text)
  for (const text of [secret,token,login.username,cookie,session.split(';')[0],'ticket=','HTTP 200','Now listening']) assert.ok(!output.includes(text),'unexpected data in Error logs')
  console.log('PASS configured ports, strict mount, SPA assets, cookie isolation, uploads and redacted Error diagnostics')

  await writeFile(settings,JSON.stringify({ASPNETCORE_HTTP_PORTS:primary,baseURL:'/nas/home',logLevel:'Debug'}))
  start()
  await ready('/nas/home')
  await get('/nas/home'+url,200)
  await get('/nas/home/api/captcha?username='+secret,200)
  await stop()
  assert.ok(output.includes('HTTP 200') && !output.includes(secret))
  console.log('PASS numeric port, nested mount, upload reuse and Debug logging')

  // An older deployment has databases but no settings file. Import its old
  // environment once, without rewriting its existing site or authentication.
  await rm(settings)
  start({ASPNETCORE_HTTP_PORTS:String(primary),PORTAL_TRUSTED_PROXIES:'192.0.2.1,192.0.2.16/28'})
  await ready()
  assert.deepEqual(JSON.parse(await readFile(settings,'utf8')),{
    ...defaults,ASPNETCORE_HTTP_PORTS:String(primary),PORTAL_TRUSTED_PROXIES:'192.0.2.1,192.0.2.16/28'
  })
  assert.deepEqual(await categoryIds(cookie),order)
  await stop()
  console.log('PASS legacy port and proxy migration with original root session and persisted category order')

  for(const invalid of [{baseURL:'//wrong'},{baseURL:'/a/../b'},{baseURL:'/_intra/app'},{ASPNETCORE_HTTP_PORTS:'0'},{PORTAL_TRUSTED_PROXIES:'invalid'},{logLevel:'unknown'}]) {
    await writeFile(settings,JSON.stringify(invalid))
    start({ASPNETCORE_URLS:host})
    await Promise.race([closed,delay(5000,undefined,{ref:false})])
    assert.ok(child.exitCode!==null && child.exitCode!==0)
    assert.ok(output.includes('settings.json') && output.includes(Object.keys(invalid)[0]))
    assert.deepEqual(JSON.parse(await readFile(settings,'utf8')),invalid)
  }
  console.log('PASS malformed configuration fails without overwriting settings')
} finally {
  await stop()
  await rm(cwd,{recursive:true,force:true,maxRetries:3})
}
