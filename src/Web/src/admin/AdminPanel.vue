<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { AppWindow, ChevronRight, Folder, KeyRound, Network, RefreshCw, Settings2, ShieldCheck, UserRound, UsersRound } from 'lucide-vue-next'
import { api } from '../api'
import ConfirmDialog from './ConfirmDialog.vue'
import { discardChanges, provideConfirmation } from './confirmation'
import SiteSettings from './SiteSettings.vue'
import People from './People.vue'
import Catalog from './Catalog.vue'
import PolicyPreview from './PolicyPreview.vue'
import ClientsPage from './ClientsPage.vue'
import ProxyPage from './ProxyPage.vue'
import { endpoint, type AdminState } from './model'
import './admin.css'

defineProps<{ user: { id: string; username: string } }>()
const emit = defineEmits<{ close: []; refresh: []; logout: [] }>()
const tabs = [
  { id: 'site', title: '站点设置', icon: Settings2, hint: '访问地址、站点外观与新用户默认布局' },
  { id: 'users', title: '用户', icon: UserRound, hint: '管理账号、登录要求与个人例外' },
  { id: 'groups', title: '用户组', icon: UsersRound, hint: '为多名成员设置共同的登录要求和访问规则' },
  { id: 'categories', title: '应用分组', icon: Folder, hint: '整理入口，设置分组在主页的默认显示方式' },
  { id: 'apps', title: '应用', icon: AppWindow, hint: '设置入口、图标和应用接入方式' },
  { id: 'preview', title: '权限预览', icon: ShieldCheck, hint: '按用户核对已保存的显示权、访问权及规则来源' },
  { id: 'clients', title: 'OIDC 客户端', icon: KeyRound, hint: '为支持 OIDC 的应用登记回调地址并管理密钥' },
  { id: 'proxy', title: '反向代理', icon: Network, hint: '为原生 Nginx 和 Nginx Proxy Manager 生成配置' },
] as const
type Tab = (typeof tabs)[number]['id']
const current = ref<Tab>('site')
const page = computed(() => tabs.find(item => item.id === current.value)!)
const data = ref<AdminState>()
const error = ref('')
const loading = ref(false)
const selectedId = ref('')
const siteDirty = ref(false)
const refreshKey = ref(0)
const { question, ask, answer } = provideConfirmation()

async function canLeave() {
  return !siteDirty.value || await ask(discardChanges('站点设置'))
}
defineExpose({ canLeave })
async function go(tab: Tab, id = '') {
  if (tab === current.value && !id) return
  if (!await canLeave()) return
  siteDirty.value = false
  selectedId.value = id
  current.value = tab
}
let round = 0
async function load() {
  const ticket = ++round
  loading.value = true
  error.value = ''
  try {
    const result = await api<AdminState>(endpoint('state'))
    if (ticket !== round) return
    for (const app of result.apps) {
      if (!app.categoryIds?.length) app.categoryIds = app.categoryId ? [app.categoryId] : []
    }
    data.value = result
  } catch (e) {
    if (ticket === round) error.value = (e as Error).message
  } finally {
    if (ticket === round) loading.value = false
  }
}
async function saved() {
  siteDirty.value = false
  await load()
  emit('refresh')
}
async function reload() {
  if (!await canLeave()) return
  await load()
  if (!error.value) {
    siteDirty.value = false
    if (current.value === 'users' || current.value === 'apps') selectedId.value = ''
    refreshKey.value++
  }
}
onMounted(load)
</script>

<template>
  <div class="portal-admin">
    <ConfirmDialog v-if="question" :question="question" @answer="answer" />
    <aside>
      <nav aria-label="管理功能">
        <button v-for="tab in tabs" :key="tab.id" type="button" :aria-current="current === tab.id ? 'page' : undefined" @click="go(tab.id)">
          <component :is="tab.icon" :size="17" /> {{ tab.title }}
          <ChevronRight v-if="current === tab.id" class="adm-next" :size="14" />
        </button>
      </nav>
    </aside>
    <div class="adm-page">
      <div class="adm-heading">
        <div>
          <h2>{{ page.title }}</h2>
          <p>{{ page.hint }}</p>
        </div>
        <button type="button" class="icon-btn" aria-label="重新加载" title="重新加载" :disabled="loading" @click="reload">
          <RefreshCw :size="17" :class="{ 'adm-loading': loading }" />
        </button>
      </div>
      <div v-if="error" class="adm-error" role="alert">{{ error }} <button type="button" class="btn" @click="reload">重试</button></div>
      <div v-if="!data && !error" class="adm-empty" role="status">正在加载站点数据…</div>
      <div v-if="data" :key="current + refreshKey" class="adm-content">
        <SiteSettings v-if="current === 'site'" :site="data.site" @dirty="siteDirty = $event" @saved="saved" />
        <People v-else-if="current === 'users' || current === 'groups'" :kind="current" :data="data" :own-id="user.id" :selected-id="selectedId"
                @saved="saved" @preview="go('preview', $event)" @member="go('users', $event)" />
        <Catalog v-else-if="current === 'apps' || current === 'categories'" :kind="current" :data="data" :selected-id="selectedId"
                 @saved="saved" @go="go" />
        <PolicyPreview v-else-if="current === 'preview'" :data="data" :selected-id="selectedId" @edit="go('users', $event)" />
        <ClientsPage v-else-if="current === 'clients'" :data="data" :selected-id="selectedId" @edit="go('apps', $event)" />
        <ProxyPage v-else :data="data" :selected-id="selectedId" @edit="go('apps', $event)" />
      </div>
    </div>
  </div>
</template>
