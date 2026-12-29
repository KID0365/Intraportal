<script setup lang="ts">
import { ref,watch,computed,onUnmounted } from 'vue'
import { ArrowRight, UserRound, RefreshCw, KeyRound, ChevronDown } from 'lucide-vue-next'
import PasswordField from './PasswordField.vue'
import { api, ApiError } from './api'
import { basePath, homePath } from './paths'
import type { Site } from './types'

const props=defineProps<{ setup:boolean; site:Site }>()
const emit=defineEmits<{signedIn:[]}>()
const fields=ref({username:'',password:'',captcha:'',token:'',examples:true})
const draft=ref({...props.site,publicUrl:props.site.publicUrl||window.location.origin})
const working=ref(false)
const error=ref('')
const challenge=ref<{id:string;image:string;required:boolean}>()
const captchaError=ref('')
const challengeBusy=ref(false)
const hasChallenge=computed(()=>challenge.value?.required)
let tick=0
let request=0
let lastName=''
watch(()=>fields.value.username,()=>{
  if(props.setup)return
  window.clearTimeout(tick)
  request++
  challenge.value=undefined
  challengeBusy.value=false
  captchaError.value=''
  fields.value.captcha=''
  if(fields.value.username.trim()) tick=window.setTimeout(()=>reloadCaptcha(),350)
})
onUnmounted(()=>window.clearTimeout(tick))
async function reloadCaptcha(){
  window.clearTimeout(tick)
  const name=fields.value.username.trim()
  if(props.setup || !name) return
  const mine=++request
  challengeBusy.value=true
  captchaError.value=''
  try {
    const ch=await api<{id:string;image:string;required:boolean}>('/api/captcha?username='+encodeURIComponent(name))
    if(mine!==request)return
    lastName=name
    challenge.value=ch
    fields.value.captcha=''
  }catch(e){
    if(mine===request)captchaError.value=(e as Error).message
  }finally{if(mine===request) challengeBusy.value=false}
}
async function submit(){
  if(working.value) return
  error.value=''
  working.value=true
  try{
    const {username,password,captcha,token,examples}=fields.value
    if (props.setup){
      await api('/api/setup',{method:'POST',body:JSON.stringify({username,password,token,site:draft.value,examples})})
    }else{
      if(!challenge.value||username!==lastName)await reloadCaptcha()
      if(hasChallenge.value && !fields.value.captcha){
        error.value='请输入图形验证码'
        return
      }
      await api('/api/login',{method:'POST',body:JSON.stringify({username,password,captchaId:challenge.value?.id,captcha})})
    }
    emit('signedIn')
  }catch(e){
    error.value=(e as Error).message
    if(!props.setup && (hasChallenge.value || (e instanceof ApiError && e.captchaRequired))) await reloadCaptcha()
  }finally{working.value=false}
}
</script>
<template>
  <div class="auth-wrap">
    <form class="auth-card" :class="{setup}" @submit.prevent="submit">
      <header>
        <h1>{{ setup ? '创建家庭门户' : '欢迎回来' }}</h1>
        <p>{{ setup ? '设置站点和首位管理员，开始使用你的桌面。' : '登录后即可使用为你开放的应用。' }}</p>
      </header>
      <div v-if="setup" class="form-stack">
        <label>站点名称<input v-model.trim="draft.name" maxlength="80" required autocomplete="off"></label>
        <label>初始化凭据
          <span class="with-icon"><KeyRound :size="17"/><input v-model.trim="fields.token" type="password" required placeholder="输入一次性凭据" autocomplete="off"></span>
          <small>查看 config/setup-token.txt，或部署时设置的 PORTAL_SETUP_TOKEN。</small>
        </label>
      </div>
      <label>{{ setup?'管理员用户名':'用户名' }}
        <span class="with-icon">
          <UserRound :size="18"/>
          <input v-model.trim="fields.username" autocomplete="username" maxlength="64" placeholder="请输入用户名" required autocapitalize="off" spellcheck="false">
        </span>
      </label>
      <PasswordField v-model="fields.password" label="密码" lock required placeholder="请输入密码"
                     :autocomplete="setup?'new-password':'current-password'" :minlength="setup?4:1"
                     :hint="setup?'至少 4 个字符，包含大写字母、小写字母、数字、符号中的至少两类。':''" />
      <template v-if="setup">
        <details>
          <summary>部署地址与时区<ChevronDown :size="16"/></summary>
          <div class="form-stack">
            <label>门户公开地址<input v-model.trim="draft.publicUrl" type="url" required><small>对接 OIDC 时填写浏览器使用的 HTTPS 根地址。</small></label>
            <label>反代访问门户的内部地址<input v-model.trim="draft.proxyUrl" type="url" required></label>
            <small v-if="basePath">两个地址都只填写协议、主机和端口。门户自动添加路径前缀 {{ basePath }}。</small>
            <label>时区<input v-model.trim="draft.timeZone" required placeholder="Asia/Shanghai"></label>
          </div>
        </details>
        <label class="check-row"><input type="checkbox" v-model="fields.examples">添加示例分组及应用，稍后可修改地址</label>
      </template>
      <div v-if="hasChallenge && challenge" class="captcha-field">
        <label for="login-captcha">图形验证码</label>
        <span class="captcha-line">
          <input id="login-captcha" v-model.trim="fields.captcha" inputmode="text" autocapitalize="characters"
            autocomplete="off" autocorrect="off" spellcheck="false" required minlength="5" maxlength="5"
            placeholder="5 位验证码" aria-describedby="captcha-hint">
          <button type="button" class="refresh" aria-label="更换验证码" @click="reloadCaptcha" :disabled="challengeBusy"><img :src="challenge.image" alt="图形验证码"><RefreshCw :size="15" /></button>
        </span>
        <small id="captcha-hint">含数字和英文字母，不区分大小写。</small>
      </div>
      <p v-if="captchaError" class="error-line">{{ captchaError }} <button class="text-btn" type="button" @click="reloadCaptcha">重新获取</button></p>
      <p v-if="error" class="error-line" role="alert">{{error}}</p>
      <button class="btn primary submit" :disabled="working" type="submit">{{working?'正在验证…':setup?'完成初始化':'登录'}}<ArrowRight :size="18"/></button>
      <a v-if="!setup" :href="homePath" class="browse">返回主页</a>
    </form>
  </div>
</template>
<style scoped>
.auth-wrap{display:grid;place-items:center;padding:clamp(16px,6vh,78px) 0 60px;animation:arrive .3s ease}
.auth-card{display:grid;grid-template-columns:minmax(0,1fr);gap:19px;width:min(100%,420px);border-radius:24px;border:1px solid var(--line);background:color-mix(in srgb,var(--panel-solid) 92%,transparent);backdrop-filter:blur(26px);padding:clamp(22px,4vw,36px);box-shadow:var(--shadow)}
.auth-card.setup{width:min(100%,510px);gap:16px}
h1{font-size:27px;letter-spacing:.01em;margin:0 0 6px;font-weight:700}
header p{color:var(--muted);margin:0;font-size:14px}
.with-icon{display:block;position:relative;color:var(--muted)}
.with-icon>svg{position:absolute;top:50%;left:14px;transform:translateY(-50%)}
.auth-card .with-icon input{padding-left:43px;min-height:48px}
summary,.captcha-line,.refresh{display:flex;align-items:center;gap:8px;font-size:13px}
summary{cursor:pointer;justify-content:space-between;color:var(--accent-text);min-height:30px}
details[open] summary{margin-bottom:10px}
details[open] svg{transform:rotate(180deg)}
.captcha-field{display:grid;grid-template-columns:minmax(0,1fr);gap:7px}
#login-captcha{width:0;flex:1;padding:9px}
#login-captcha::placeholder{font-size:13px}
.refresh{padding:0;border:0;background:transparent;color:var(--muted)}
.refresh img{height:auto;width:clamp(116px,32vw,152px)}
.browse{color:var(--muted);font-size:13px;text-decoration:none;text-align:center}
.browse:hover{color:var(--accent-text)}
.auth-card .submit{justify-content:space-between;min-height:48px;padding:11px 18px;font-size:15px;margin-top:2px}
</style>
