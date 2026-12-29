<script setup lang="ts">
import { computed,ref,onMounted } from 'vue'
import { Check, X, Pencil, RotateCcw } from 'lucide-vue-next'
import AppOrderList from './AppOrderList.vue'
import PasswordField from './PasswordField.vue'
import AssetField from './admin/AssetField.vue'
import {api, notify} from './api'
import {appsInCategory, orderByIds, readLoginBackground, rememberLoginBackground, themes, usableImage, type PortalState, type PortalApp, type Preferences} from './types'

const props=defineProps<{state:PortalState; editId:string; orderScope?:string; mobile:boolean}>()
const emit=defineEmits<{close:[];saved:[];preview:[preferences?:Preferences]}>()
const tabs = [{id:'theme',name:'外观'}, {id:'apps',name:'图标与排序'}, {id:'password',name:'密码'}]
const tab=ref(props.editId||props.orderScope!==undefined?'apps':'theme')
const dialog=ref<HTMLDialogElement>()
const saving=ref(false)
const error=ref('')
const status=ref('')
const edited=ref(props.editId)
const scope=ref(props.orderScope??'')
const uploads=ref(0)
const password=ref({currentPassword:'',newPassword:'',confirmation:''})
const initialBackground=readLoginBackground()
const loginBackground=ref({...initialBackground})
const loginChanged=computed(()=>loginBackground.value.src!==initialBackground.src||loginBackground.value.mode!==initialBackground.mode)
const draft=ref<Preferences>(JSON.parse(JSON.stringify(props.state.preferences)))
const changed=computed(()=>loginChanged.value||JSON.stringify(draft.value)!==JSON.stringify(props.state.preferences))
const category=computed(()=>props.state.categories.find(c=>c.id===scope.value))
const ordered=computed(()=>category.value
  ? appsInCategory(props.state.apps,category.value,draft.value)
  : orderByIds(props.state.apps,draft.value.order))
const customized=computed(()=>scope.value?draft.value.categoryOrders?.[scope.value]?.length:draft.value.order.length)
function categoryNames(app:PortalApp){
  const ids=app.categoryIds??[app.categoryId]
  return props.state.categories.filter(c=>ids.includes(c.id)).map(c=>c.name).join(' · ')
}
function uploading(b:boolean){uploads.value+=b?1:-1}
function reorder(ids:string[]){
  if(scope.value)draft.value.categoryOrders={...draft.value.categoryOrders,[scope.value]:ids}
  else draft.value.order=ids
}
function resetAppearance(){
  draft.value={...draft.value,theme:'',layout:props.mobile?draft.value.layout:'',background:'',backgroundMode:''}
  loginBackground.value={src:'',mode:''}
  emit('preview',draft.value)
}
function close(){
  if(saving.value)return
  dialog.value?.close()
}
onMounted(()=>{
  dialog.value?.showModal()
  if(edited.value)dialog.value?.querySelector('.app-editor')?.scrollIntoView({block:'nearest'})
})
async function save(){
  if(saving.value||uploads.value)return
  error.value=''
  saving.value=true
  try{
    if(tab.value==='password'){
      const {currentPassword,newPassword,confirmation}=password.value
      if(confirmation!==newPassword) throw new Error('两次输入的密码不一致')
      await api('/api/password',{method:'POST',body:JSON.stringify({currentPassword,newPassword})})
      if(changed.value){
        password.value={currentPassword:'',newPassword:'',confirmation:''}
        tab.value='theme'
        status.value='密码已修改，请保存其余个人设置。'
        return
      }
      notify('密码已修改','success')
    }else{
      if(loginBackground.value.src && !usableImage(loginBackground.value.src)) throw new Error('登录背景请使用 HTTP、HTTPS 或上传的图片')
      const icons=Object.fromEntries(Object.entries(draft.value.icons).filter(([,icon])=>icon))
      const changes=Object.entries(draft.value.categoryOrders??{}).filter(([id,ids])=>
        JSON.stringify(ids)!==JSON.stringify(props.state.preferences.categoryOrders?.[id]??[]))
      const categoryOrders=changes.length?Object.fromEntries(changes):undefined
      await api('/api/preferences',{method:'PUT',body:JSON.stringify({...draft.value,icons,categoryOrders})})
      if(loginChanged.value){
        try{rememberLoginBackground(loginBackground.value.src,loginBackground.value.mode)}
        catch{throw new Error('桌面已保存，浏览器限制了本地存储，未能记住登录背景')}
      }
      notify('个人设置已保存','success')
    }
    emit('saved')
    dialog.value?.close()
  }catch(e){error.value=(e as Error).message}
  finally{saving.value=false}
}
</script>
<template>
  <dialog ref="dialog" class="sheet personal" aria-labelledby="personal-title" @close="emit('preview');emit('close')" @cancel="saving&&$event.preventDefault()">
    <header class="sheet-head">
      <h2 id="personal-title">个人设置</h2>
      <button class="icon-btn" :disabled="saving" aria-label="关闭" @click="close"><X :size="20"/></button>
    </header>
    <nav aria-label="个人设置"><button v-for="t in tabs" :key="t.id" :aria-pressed="tab===t.id" :disabled="saving" @click="tab=t.id;error=''">{{t.name}}</button></nav>
    <form class="profile-form" @submit.prevent="save">
      <div v-if="tab==='theme'" class="sheet-body">
        <div>
          <div class="section-title">
            <b>桌面皮肤</b><button type="button" class="text-btn" @click="draft.theme='';emit('preview',draft)">{{ draft.theme ? '跟随站点' : '已跟随站点' }}</button>
          </div>
          <div class="choices">
            <button v-for="theme in themes" type="button" :key="theme.id" :aria-pressed="(draft.theme||state.site.theme)===theme.id"
             @click="draft.theme=theme.id;emit('preview',draft)"><span :style="{background:theme.swatch}"/>{{theme.name}}</button>
          </div>
        </div>
        <div v-if="!mobile">
          <div class="section-title"><b>应用布局</b></div>
          <div class="choices">
            <button v-for="(label,layout) of { '':'跟随站点',grid:'分组',rows:'平铺' }" type="button" :key="layout" :aria-pressed="draft.layout===layout"
             @click="draft.layout=layout;emit('preview',draft)">{{label}}</button>
          </div>
        </div>
        <AssetField v-model="draft.background" v-model:mode="draft.backgroundMode" label="个人主页背景" background
                    :site-src="state.site.homeBackground" :site-mode="state.site.homeBackgroundMode" @uploading="uploading"
                    @update:model-value="emit('preview',draft)" @update:mode="emit('preview',draft)"/>
        <section>
          <AssetField v-model="loginBackground.src" v-model:mode="loginBackground.mode" label="仅在此浏览器记住登录背景" background
                      :site-src="state.site.loginBackground" :site-mode="state.site.loginBackgroundMode" @uploading="uploading"/>
          <p class="hint">共用此浏览器的人都能看到登录背景。清空后跟随站点。</p>
        </section>
      </div>
      <div v-else-if="tab==='apps'" class="sheet-body order-settings">
        <section>
          <div class="section-title">
            <label for="order-scope">排序范围</label>
            <button class="text-btn" type="button" :disabled="saving||!customized" @click="reorder([])">
              <RotateCcw :size="14"/>{{scope?'恢复分组默认排序':'恢复站点排序'}}
            </button>
          </div>
          <select id="order-scope" aria-label="排序范围" v-model="scope" :disabled="saving||uploads>0" @change="edited=''">
            <option value="">平铺 · 全部应用</option>
            <optgroup label="应用分组">
              <option v-for="group in state.categories" :key="group.id" :value="group.id">{{group.name}}</option>
            </optgroup>
          </select>
          <p class="hint">拖动手柄、点箭头或按 Alt + ↑ / ↓。各组与平铺独立排序，共用个人图标。</p>
        </section>
        <AppOrderList v-if="ordered.length" :key="scope" :apps="ordered" :icons="draft.icons" :disabled="saving" @reorder="reorder">
          <template #subtitle="{app}"><small v-if="!scope">{{categoryNames(app)}}</small></template>
          <template #action="{app}">
            <button class="icon-btn" type="button" :aria-label="'修改图标 '+app.name" :aria-expanded="edited===app.id" @click="edited=edited===app.id?'':app.id"><Pencil :size="16"/></button>
          </template>
          <template #editor="{app}">
            <div v-if="edited===app.id" class="app-editor">
              <AssetField :model-value="draft.icons[app.id]||''" label="个人图标，清空后使用原图标" @uploading="uploading" @update:model-value="draft.icons[app.id]=$event"/>
            </div>
          </template>
        </AppOrderList>
        <p v-else class="hint">暂无可编辑的应用。</p>
      </div>
      <div v-else class="sheet-body">
        <div><b>{{state.user?.username}}</b><p class="hint">{{state.user?.expiresOn?'账号有效至 '+state.user.expiresOn:'未设置账号截止日期'}}</p></div>
        <PasswordField v-model="password.currentPassword" label="当前密码" required autocomplete="current-password" />
        <PasswordField v-model="password.newPassword" label="新密码" required autocomplete="new-password"
                       :minlength="state.user?.effective.minLength"
                       :hint="`至少 ${state.user?.effective.minLength} 个字符，包含大小写字母、数字和符号中的至少 ${state.user?.effective.strength} 类。`" />
        <PasswordField v-model="password.confirmation" label="确认新密码" required autocomplete="new-password" />
      </div>
      <footer>
        <p v-if="error" role="alert" class="error-line">{{error}}</p>
        <p v-else-if="status" role="status" class="hint">{{status}}</p>
        <div class="sheet-actions">
          <button type="button" v-if="tab==='theme'" style="margin-right:auto" class="text-btn" @click="resetAppearance"><RotateCcw :size="14"/>恢复默认</button>
          <button type="button" class="btn" :disabled="saving" @click="close">取消</button>
          <button type="submit" class="btn primary" :disabled="saving||uploads>0"><Check :size="16"/>{{saving?'保存中…':tab==='password'?'修改密码':'保存'}}</button>
        </div>
      </footer>
    </form>
  </dialog>
</template>
<style scoped>
.personal{width:min(530px,100% - 28px)}
.personal[open]{display:flex;flex-direction:column;overflow:hidden}
.personal .sheet-head{padding-block:13px;border-bottom:0}
.personal nav{display:flex;gap:12px;padding:0 22px;border-bottom:1px solid var(--line)}
.personal nav button{padding:6px 5px 12px;color:var(--muted);font-size:14px;min-height:42px}
.personal nav button[aria-pressed=true]{color:var(--accent-text);box-shadow:inset 0 -2px 0 var(--accent)}
.personal .profile-form{display:flex;flex-direction:column;overflow:hidden;min-height:0}
.personal .sheet-body{overflow:auto;gap:18px}
footer{display:grid;gap:10px;padding:16px 20px;border-top:1px solid var(--line)}
.choices,.choices button,.section-title{display:flex;align-items:center}
.choices{gap:8px}
.choices button{justify-content:center;border:1px solid var(--line);color:var(--muted);flex:1;border-radius:12px;padding:10px 3px;gap:7px;font-size:14px;min-height:46px}
.choices button[aria-pressed=true]{border-color:var(--accent);color:var(--accent-text);background:var(--accent-soft)}
.choices button span{width:25px;height:25px;border-radius:50%}
.section-title{justify-content:space-between;margin-bottom:8px;font-size:14px}
.section-title .text-btn{min-height:25px;font-size:13px}
section .hint{margin-top:9px}
.personal .order-settings{gap:10px}
.order-settings select{width:100%;height:43px;background:var(--bg);border:1px solid var(--line);border-radius:11px;padding:0 10px}
.order-settings small{display:block;font-size:12px;margin-top:2px}
.app-editor{padding:16px 10px;margin:3px 0 14px;background:var(--bg);border-radius:13px}
@media(max-width:440px){
  .personal nav{padding:0 12px}
  .choices button{font-size:13px;gap:4px}
  .sheet-actions .text-btn{font-size:12px;padding:0}
  footer{padding:12px}
}
</style>
