<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { KeyRound, Pencil, Plus, RotateCcw, Trash2 } from 'lucide-vue-next'
import { api, notify } from '../api'
import { basePath } from '../paths'
import AdminSheet from './AdminSheet.vue'
import { useConfirm } from './confirmation'
import CopyBox from './CopyBox.vue'
import { endpoint, type AdminState } from './model'

type Client = { clientId: string; appId: string; name: string; redirectUris: string[]; requirePkce: boolean; enabled: boolean }
type Secret = { clientId: string; secret: string }
const props = defineProps<{ data: AdminState; selectedId: string }>()
defineEmits<{ edit: [id: string] }>()
const eligible = computed(() => props.data.apps.filter(a => a.mode === 'oidc'))
const filter = ref(props.selectedId)
const clients = ref<Client[]>([])
const displayed = computed(() => clients.value.filter(c => !filter.value || filter.value === c.appId))
const provider = computed(() => props.data.site.publicUrl.replace(/\/+$/, '') + basePath)
// OpenIddict retains the root slash but does not append one to a non-empty PathBase.
const issuerSuffix = basePath ? '' : '/'
const addresses = [
  ['签发者（Issuer）', issuerSuffix],
  ['发现文档（Discovery）', '/.well-known/openid-configuration'],
  ['授权地址', '/connect/authorize'],
  ['令牌地址', '/connect/token'],
  ['用户信息', '/connect/userinfo'],
  ['公钥集', '/connect/jwks'],
  ['撤销令牌', '/connect/revoke'],
]
const secret = ref<Secret>()
const original = ref('')
const draft = ref(empty())
const modifying = ref(false)
const open = ref(false)
const busy = ref(false)
const loading = ref(false)
const error = ref('')
const issue = ref('')
const ask = useConfirm()
function empty() {
  return { clientId: '', name: '', appId: '', uris: '', requirePkce: false, enabled: true }
}
function appName(id: string) {
  return props.data.apps.find(a => a.id === id)?.name || id
}
async function load() {
  loading.value = true
  error.value = ''
  try {
    clients.value = await api<Client[]>(endpoint('clients'))
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    loading.value = false
  }
}
onMounted(load)
function edit(client?: Client) {
  modifying.value = !!client
  const initial = filter.value || eligible.value[0]?.id || ''
  draft.value = client ? {
    clientId: client.clientId, name: client.name, appId: client.appId, enabled: client.enabled,
    requirePkce: client.requirePkce, uris: client.redirectUris.join('\n'),
  } : { ...empty(), appId: initial, name: appName(initial), clientId: initial }
  original.value = JSON.stringify(draft.value)
  issue.value = ''
  open.value = true
}
function pickApp(e: Event) {
  const next = (e.target as HTMLSelectElement).value
  if (!modifying.value && draft.value.clientId === draft.value.appId) draft.value.clientId = next
  if (draft.value.name === appName(draft.value.appId)) draft.value.name = appName(next)
  draft.value.appId = next
}
async function save() {
  if (busy.value) return
  const { uris, clientId, ...rest } = draft.value
  if (clientId === '.' || clientId === '..') {
    issue.value = '请使用有效的客户端 ID。'
    return
  }
  const redirectUris = [...new Set(uris.split(/\r?\n/).map(u => u.trim()).filter(Boolean))]
  if (!redirectUris.length) {
    issue.value = '请填写应用提供的回调地址。'
    return
  }
  issue.value = ''
  busy.value = true
  try {
    const body = { ...rest, redirectUris }
    if (modifying.value) {
      await api(endpoint('clients', clientId), { method: 'PUT', body: JSON.stringify(body) })
      notify('客户端已保存', 'success')
    } else {
      secret.value = await api<Secret>(endpoint('clients'), { method: 'POST', body: JSON.stringify({ ...body, clientId }) })
    }
    if (filter.value) filter.value = rest.appId
    open.value = false
    await load()
  } catch (e) {
    issue.value = (e as Error).message
  } finally {
    busy.value = false
  }
}
async function change(client: Client, action: 'rotate' | 'delete') {
  const rotate = action === 'rotate'
  if (busy.value || !await ask({
    kind: rotate ? 'credential' : 'delete',
    title: rotate ? '重置客户端密钥？' : '移除 OIDC 客户端？',
    subject: client.name, detail: '客户端 ID · ' + client.clientId,
    message: rotate
      ? '原密钥将立即失效。请在目标应用的 OIDC 配置中填入新密钥，以免影响登录。'
      : '移除后，该客户端将无法再通过门户登录。此操作无法撤销。',
    action: rotate ? '重置密钥' : '移除客户端',
  })) return
  busy.value = true
  try {
    const url = endpoint('clients', client.clientId)
    if (rotate) secret.value = await api<Secret>(url + '/rotate', { method: 'POST' })
    else {
      await api(url, { method: 'DELETE' })
      notify('已移除客户端', 'success')
      await load()
    }
  } catch (e) {
    notify((e as Error).message, 'error')
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="adm-toolbar">
    <select v-model="filter" aria-label="按应用筛选客户端">
      <option value="">全部应用</option>
      <option v-for="app in eligible" :key="app.id" :value="app.id">{{ app.name }}</option>
    </select>
    <button class="btn primary" type="button" :disabled="!eligible.length || loading || busy" @click="edit()"><Plus :size="16" />新增客户端</button>
  </div>
  <div v-if="error" class="adm-error" role="alert">{{ error }} <button class="btn" type="button" @click="load">重试</button></div>
  <p v-else-if="loading" class="adm-empty" role="status">加载客户端…</p>
  <div v-else-if="displayed.length" class="adm-list">
    <article v-for="client in displayed" :key="client.clientId" class="adm-row">
      <div class="adm-summary">
        <span class="adm-identity"><KeyRound :size="19" /></span>
        <div>
          <div class="adm-inline">
            <h3>{{ client.name }}</h3>
            <span v-if="!client.enabled" class="adm-tag attention">已禁用</span>
            <span v-if="client.requirePkce" class="adm-tag">PKCE</span>
          </div>
          <p class="adm-muted">{{ appName(client.appId) }} · {{ client.clientId }}</p>
          <p v-for="uri in client.redirectUris" :key="uri" class="adm-note">{{ uri }}</p>
        </div>
      </div>
      <div class="adm-actions">
        <button type="button" class="btn" :disabled="busy" @click="edit(client)"><Pencil :size="14" />编辑</button>
        <button type="button" class="btn" :disabled="busy" @click="change(client,'rotate')"><RotateCcw :size="14" />重置密钥</button>
        <button type="button" class="icon-btn adm-delete" :aria-label="'移除' + client.name" title="移除客户端" :disabled="busy" @click="change(client, 'delete')"><Trash2 :size="16" /></button>
      </div>
    </article>
  </div>
  <p v-else-if="eligible.length" class="adm-empty">暂无客户端，请登记应用提供的回调地址。</p>
  <div v-else class="adm-empty">
    <p>请先为应用选择 OIDC 认证方式。</p><br />
    <button type="button" class="btn" @click="$emit('edit','')">管理应用</button>
  </div>
  <h3 class="adm-subtitle">身份提供方地址</h3>
  <p v-if="!provider.startsWith('https://')" class="adm-hint">公开地址仍使用 HTTP，请先在站点设置和反向代理中启用 HTTPS，再接入 OIDC。</p>
  <div class="adm-grid">
    <CopyBox v-for="[label, path] in addresses" :key="label" :value="provider + path" :label="label" />
  </div>
  <AdminSheet v-if="open" :title="modifying ? '编辑客户端' : '新增客户端'" :busy="busy" :error="issue" :dirty="JSON.stringify(draft) !== original" @close="open = false" @submit="save">
    <div class="adm-stack">
      <label class="adm-field">关联应用
        <select :value="draft.appId" required @change="pickApp">
          <option v-for="app in eligible" :key="app.id" :value="app.id">{{ app.name }}</option>
        </select>
      </label>
      <div class="adm-grid">
        <label class="adm-field">客户端名称<input v-model.trim="draft.name" required maxlength="80" /></label>
        <label class="adm-field">客户端 ID<input v-model.trim="draft.clientId" :disabled="modifying" pattern="[a-zA-Z0-9_.\-]{1,80}" maxlength="80" required autocomplete="off" /></label>
      </div>
      <label class="adm-field">回调地址
        <textarea v-model="draft.uris" required rows="4" spellcheck="false" placeholder="https://files.example.com/oidc/callback" />
        <small>每行填写一个完整的 HTTPS 回调地址，最多 32 条。端口、路径和结尾斜杠都需与应用配置一致。</small>
        <small v-if="basePath">使用目标应用提供的地址，门户前缀 {{ basePath }} 不会自动添加到回调中。</small>
      </label>
      <div>
        <label class="adm-check"><input v-model="draft.enabled" type="checkbox" />启用客户端</label>
        <label class="adm-check"><input v-model="draft.requirePkce" type="checkbox" />强制使用 PKCE</label>
        <p class="adm-muted">先确认客户端支持 PKCE，再启用强制检查。</p>
      </div>
    </div>
  </AdminSheet>
  <AdminSheet v-if="secret" title="保存客户端凭据" @close="secret = undefined">
    <div class="adm-stack">
      <p class="adm-hint">密钥仅显示这一次。请复制到对应应用的 OIDC 配置中并妥善保管。</p>
      <CopyBox label="客户端 ID" :value="secret.clientId" />
      <CopyBox label="客户端密钥" :value="secret.secret" />
      <CopyBox label="签发者地址" :value="provider + issuerSuffix" />
    </div>
    <template #actions>
      <button class="btn primary" type="button" @click="secret = undefined">已安全保存</button>
    </template>
  </AdminSheet>
</template>
