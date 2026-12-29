<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { Pencil } from 'lucide-vue-next'
import { api } from '../api'
import { endpoint, modes, type AdminState } from './model'
import CopyBox from './CopyBox.vue'

const props = defineProps<{ data: AdminState; selectedId: string }>()
defineEmits<{ edit: [id: string] }>()
const selected = ref(props.selectedId || props.data.apps.find(a => a.mode === 'proxy')?.id || props.data.apps[0]?.id || '')
const kind = ref<'nginx' | 'npm'>('nginx')
const entry = computed(() => props.data.apps.find(a => a.id === selected.value))
const address = computed(() => {
  try { return new URL(entry.value?.url || '') } catch { return null }
})
type ProxyConfig = { nginx: string; npm: string; notes: string }
const templates = ref<ProxyConfig>()
const loading = ref(false)
const error = ref('')
watch(entry, async (app, _, onCleanup) => {
  let active = true
  onCleanup(() => { active = false })
  loading.value = false
  error.value = ''
  templates.value = undefined
  if (!app?.upstreamUrl) return
  loading.value = true
  try {
    const result = await api<ProxyConfig>(endpoint('proxy', app.id))
    if (active) templates.value = result
  } catch (e) {
    if (active) error.value = (e as Error).message
  } finally {
    if (active) loading.value = false
  }
}, { immediate: true })
</script>

<template>
  <div class="adm-toolbar">
    <select v-model="selected" aria-label="待配置应用" :disabled="!data.apps.length">
      <option value="" disabled>选择应用</option>
      <option v-for="app in data.apps" :key="app.id" :value="app.id">{{ app.name }} · {{ modes[app.mode] }}</option>
    </select>
    <select v-model="kind" aria-label="反向代理类型">
      <option value="nginx">原生 Nginx</option>
      <option value="npm">Nginx Proxy Manager</option>
    </select>
    <button class="btn" type="button" @click="$emit('edit',selected)"><Pencil :size="14" />{{ entry ? '编辑应用' : '管理应用' }}</button>
  </div>
  <template v-if="entry">
    <div class="adm-hint proxy-route">
      <p><b>入口</b> {{ entry.url }}</p>
      <p><b>后端</b> {{ entry.upstreamUrl || '尚未填写' }}</p>
      <p v-if="entry.mode === 'proxy'"><b>身份头</b> {{ entry.header }}</p>
    </div>
    <div v-if="!entry.upstreamUrl" class="adm-empty">编辑应用，填写反向代理能够访问的后端地址后可生成配置。</div>
    <div v-else-if="error" role="alert" class="adm-error">{{ error }}</div>
    <div v-else-if="loading" role="status" class="adm-empty">正在生成配置…</div>
    <template v-else-if="templates">
      <p v-if="kind === 'npm' && address?.port" class="adm-hint">这种入口使用额外监听端口。NPM 的 Forward Port 只代表后端端口，请同步检查容器端口映射和自定义监听配置。</p>
      <p v-if="address && address.pathname !== '/'" class="adm-hint">请确认目标应用支持子路径 {{ address.pathname }}，并检查静态资源和登录回调。</p>
      <CopyBox :label="kind === 'nginx' ? 'Nginx 站点配置' : 'NPM 配置片段'" :value="templates[kind]" multiline />
      <p v-if="templates.notes" class="adm-muted notes">{{ templates.notes }}</p>
      <p class="adm-muted">门户只生成配置。请在代理服务中检查证书与上游地址，验证配置后再应用。后续修改用户和组权限无需重新生成。</p>
    </template>
  </template>
  <p v-else class="adm-empty">暂无可配置的应用。</p>
</template>

<style scoped>
.proxy-route b { display: inline-block; margin-right: 8px }
.proxy-route p + p { margin-top: 4px }
.notes { white-space: pre-wrap }
</style>
