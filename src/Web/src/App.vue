<script setup lang="ts">
import { computed, defineAsyncComponent, onMounted, onUnmounted, ref, watchEffect } from 'vue'
import { ArrowLeft, CircleAlert, CircleCheck, Info, LogIn, LogOut, Settings2, ShieldCheck } from 'lucide-vue-next'
import { api, notify, toast } from './api'
import { homePath, loginPath, safeReturn } from './paths'
import { readLoginBackground, rememberLoginBackground, resolveBackground, type PortalState, type Preferences } from './types'
import Landscape from './Landscape.vue'
import AppIcon from './AppIcon.vue'
import Desktop from './Desktop.vue'
import SignIn from './SignIn.vue'
const PersonalSettings=defineAsyncComponent(()=>import('./PersonalSettings.vue'))
const AdminPanel=defineAsyncComponent(()=>import('./admin/AdminPanel.vue'))

const state=ref<PortalState>()
const error=ref('')
const login=ref(location.pathname===loginPath || location.pathname===loginPath+'/')
const returnUrl=new URLSearchParams(location.search).get('returnUrl')
const remembered=ref(readLoginBackground())
const signingIn=computed(()=>login.value||!state.value?.initialized)
const admin=ref(false)
const adminRef=ref<{canLeave:()=>Promise<boolean>}>()
const settings=ref(false)
const editId=ref('')
const orderScope=ref<string>()
const preview=ref<Preferences>()
const preferences=computed(()=>preview.value||state.value?.preferences)
const guestLayout=ref('')
// A mobile view must not overwrite the user's saved desktop preference.
const compactView=window.matchMedia('(max-width: 850px) and (pointer: coarse)')
function isMobileView(){return /Android|iPhone|iPad|iPod|Mobile/i.test(navigator.userAgent)||compactView.matches}
const mobile=ref(isMobileView())
function updateView(){mobile.value=isMobileView()}
const layout=computed(()=>{
  const preferred=(state.value?.user?preferences.value?.layout:guestLayout.value)||state.value?.site.layout
  return !mobile.value&&preferred==='rows'?'rows':'grid'
})
const background=computed(()=>signingIn.value
  ? resolveBackground(remembered.value.src,remembered.value.mode,state.value?.site.loginBackground,state.value?.site.loginBackgroundMode)
  : resolveBackground(preferences.value?.background,preferences.value?.backgroundMode,state.value?.site.homeBackground,state.value?.site.homeBackgroundMode))
const busy=ref(false)
watchEffect(()=>{
  document.documentElement.dataset.theme=preferences.value?.theme||state.value?.site.theme||'dusk'
  document.title=(admin.value?'管理后台 · ':login.value?'登录 · ':'')+(state.value?.site.name||'内网门户')
})
let request=0
async function reload(){
  const id=++request
  error.value=''
  try{
    const result=await api<PortalState>('/api/state')
    if(id!==request)return
    if(!result?.site)throw new Error('门户服务返回了异常数据，请检查反向代理配置。')
    // A browser switching site mode can revisit the original /login document.
    // Keep explicit sign-in challenges (including OIDC reauthentication) intact.
    if(login.value && result.user && !returnUrl){
      history.replaceState(null,'',homePath)
      login.value=false
    }
    if(state.value?.user?.id!==result.user?.id){
      settings.value=false
      preview.value=undefined
      admin.value=false
    }
    if(!result.user?.isAdmin)admin.value=false
    state.value=result
    return result
  }catch(e){
    if(id!==request)return
    const text=e instanceof TypeError?'无法连接门户服务，请检查网络后重试。':(e as Error).message
    if(state.value)notify(text,'error')
    else error.value=text
  }
}
function openSettings(id='',scope?:string){
  if(busy.value)return
  editId.value=id
  orderScope.value=scope
  settings.value=true
}
function clearLocalBackground(){
  try{rememberLoginBackground('');remembered.value=readLoginBackground()}
  catch{notify('浏览器不允许修改本地设置','error')}
}
async function switchLayout(value:string){
  if(mobile.value)return
  if(!state.value?.user){guestLayout.value=value;return}
  if(layout.value===value||busy.value)return
  busy.value=true
  const current=state.value
  const updated={...current.preferences,layout:value}
  try{
    await api('/api/preferences',{method:'PUT',body:JSON.stringify({...updated,categoryOrders:undefined})})
    current.preferences=updated
  }catch(e){notify((e as Error).message,'error')}
  finally{busy.value=false}
}

function signedIn(){
  // Replace the login document itself, so requesting the desktop/mobile site reloads the destination.
  location.replace(returnUrl && safeReturn(returnUrl) ? returnUrl : homePath)
}
async function followHome(event:MouseEvent){
  if(!adminRef.value || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey)return
  event.preventDefault()
  if(await adminRef.value.canLeave())location.assign(homePath)
}
async function returnToDesktop(){
  if(!adminRef.value || await adminRef.value.canLeave())admin.value=false
}
async function logout(){
  if(busy.value || (adminRef.value && !await adminRef.value.canLeave()))return
  busy.value=true
  try{
    await api('/api/logout',{method:'POST'})
    state.value=undefined
    admin.value=false
    settings.value=false
    preview.value=undefined
    await reload()
    notify('已退出门户')
  }catch(e){notify((e as Error).message,'error')}
  finally{busy.value=false}
}
function expired(){notify('登录已失效，请重新登录','error');reload()}
function restore(e:PageTransitionEvent){if(e.persisted)location.reload()}
function resumeDesktop(){
  if(document.hidden)return
  updateView()
  if(!admin.value&&!signingIn.value&&!busy.value&&!document.querySelector('dialog[open]')){
    reload()
  }
}
onMounted(()=>{
  compactView.addEventListener('change',updateView)
  window.addEventListener('session-expired',expired)
  window.addEventListener('pageshow',restore)
  document.addEventListener('visibilitychange',resumeDesktop)
  reload()
})
onUnmounted(()=>{
  compactView.removeEventListener('change',updateView)
  window.removeEventListener('session-expired',expired)
  window.removeEventListener('pageshow',restore)
  document.removeEventListener('visibilitychange',resumeDesktop)
})
</script>
<template>
  <div class="portal" :class="{managing:admin,photo:background.src}">
    <Landscape v-bind="background"/>
    <template v-if="state">
      <header class="top">
        <a class="brand" :href="homePath" :title="state.site.name" @click="followHome">
          <AppIcon v-if="state.site.logo" :icon="state.site.logo" :size="35"/>
          <svg v-else width="37" height="37" viewBox="0 0 40 40" fill="none" aria-hidden="true">
            <path fill="var(--accent)" d="M3 17Q3 15 5 13L17 4Q20 2 23 4L35 13Q37 15 37 17V31Q37 37 31 37H9Q3 37 3 31Z"/>
            <circle fill="var(--on-accent)" cx="25.5" cy="15.5" r="3.5"/>
            <path stroke="var(--on-accent)" stroke-width="2.8" stroke-linecap="round" stroke-linejoin="round" d="M9 28L16 18L23 27L27 22L31 28"/>
          </svg>
          <strong>{{state.site.name}}</strong>
        </a>
        <nav v-if="!signingIn" aria-label="门户导航">
          <template v-if="state.user">
            <button v-if="admin" class="btn" @click="returnToDesktop"><ArrowLeft :size="17"/>返回桌面</button>
            <button v-else-if="state.user.isAdmin" class="btn manage" @click="admin=true" aria-label="管理后台" title="管理后台">
              <ShieldCheck :size="17"/><span>管理后台</span>
            </button>
            <button class="btn account" title="个人设置" aria-label="个人设置" @click="openSettings()" :disabled="busy">
              <span class="avatar">{{[...state.user.username][0]?.toUpperCase()}}</span>
              <span class="name">{{state.user.username}}</span>
              <Settings2 :size="16"/>
            </button>
            <button class="icon-btn logout" :disabled="busy" title="退出登录" aria-label="退出登录" @click="logout"><LogOut :size="18"/></button>
          </template>
          <a v-else :href="loginPath" class="btn primary"><LogIn :size="17"/>登录</a>
        </nav>
        <button v-else-if="remembered.src || remembered.mode" class="btn" @click="clearLocalBackground">恢复默认背景</button>
      </header>
      <SignIn v-if="signingIn" :setup="!state.initialized" :site="state.site" @signed-in="signedIn"/>
      <AdminPanel v-else-if="state.user?.isAdmin&&admin" ref="adminRef" :user="state.user" @refresh="reload" @close="admin=false" @logout="logout"/>
      <Desktop v-else :key="state.user?.id" :state="state" :layout="layout" :mobile="mobile" @layout="switchLayout" @edit="openSettings" @admin="admin=true"/>
      <PersonalSettings v-if="settings&&state.user" :state="state" :mobile="mobile" :edit-id="editId" :order-scope="orderScope" @saved="reload" @close="settings=false" @preview="preview=$event"/>
    </template>
    <main class="connecting" v-else>
      <template v-if="error"><CircleAlert :size="26"/><p role="alert">{{error}}</p><button class="btn" @click="reload">重新连接</button></template>
      <p v-else role="status">正在加载门户…</p>
    </main>
    <div v-if="toast" class="toast" :class="toast.type" :role="toast.type==='error'?'alert':'status'">
      <component :is="toast.type==='error'?CircleAlert:toast.type==='success'?CircleCheck:Info" :size="19"/>
      {{toast.text}}
    </div>
  </div>
</template>
<style scoped>
.portal{isolation:isolate;min-height:100vh;min-height:100dvh;width:min(max(1360px,80vw),100% - clamp(32px,10vw,180px));margin:auto}
.portal.managing{width:min(1340px,100% - clamp(24px,5vw,70px));padding-bottom:40px}
.top,.brand,.top nav,.avatar,.toast{display:flex;align-items:center}
.top{gap:14px;justify-content:space-between;min-height:88px}
.brand{font-size:19px;letter-spacing:.02em;gap:11px;min-width:0}
.brand strong,.name{overflow:hidden;white-space:nowrap;text-overflow:ellipsis}
.name{max-width:140px}
.top nav{gap:9px;flex-shrink:0}
.top .btn{border-radius:13px;flex-shrink:0}
.account{padding:5px 12px 5px 7px;gap:9px}
.avatar{justify-content:center;flex-shrink:0;background:var(--accent);color:var(--on-accent);border-radius:9px;width:29px;height:29px;font-weight:700}
.logout{color:var(--text)}
.photo .brand,.photo .logout,.photo .top .btn:not(.primary){background:var(--panel);border:1px solid var(--line);border-radius:13px}
.photo .brand{padding:5px 12px 5px 7px}
.photo .top :is(.btn,.logout):not(.primary):hover{background:var(--panel-solid)}
.connecting{display:grid;align-content:center;justify-items:center;gap:16px;text-align:center;min-height:88vh}
.toast{position:fixed;z-index:100;bottom:clamp(18px,5vh,50px);left:50%;translate:-50% 0;gap:11px;animation:arrive .18s ease-out;background:var(--panel-solid);font-size:14px;font-weight:550;border-radius:14px;padding:14px 20px;border:1px solid var(--line);box-shadow:var(--shadow);width:max-content;max-width:min(440px,92vw);overflow-wrap:anywhere}
.toast.error svg{color:var(--danger)}
.toast.success svg{color:var(--accent)}
@media(max-width:680px){
 .portal{width:calc(100% - 32px)}
 .top{min-height:71px;gap:8px}
 .top nav{gap:5px}
 .brand{font-size:17px;gap:7px}
 .brand svg{width:31px;height:31px}
 .manage span,.account .name,.account svg{display:none}
 .manage{padding:0;width:42px}
 .account{padding:5px}
 .logout{width:34px}
 .managing .top .btn{padding:6px;gap:3px}
}
</style>
