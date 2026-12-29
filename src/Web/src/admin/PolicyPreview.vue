<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { Pencil } from 'lucide-vue-next'
import { api } from '../api'
import AppIcon from '../AppIcon.vue'
import { categoryNames, endpoint, modes, present, type AdminState, type Preview } from './model'

const props = defineProps<{ data: AdminState; selectedId: string }>()
defineEmits<{ edit: [id: string] }>()
const selected = ref(props.selectedId || props.data.users[0]?.id || '')
const user = computed(() => props.data.users.find(u => u.id === selected.value))
const results = ref<Preview[]>([])
const loading = ref(false)
const error = ref('')
const query = ref('')
const filtered = computed(() => props.data.apps
  .filter(a => present([a.id, a.name, a.url, ...a.categoryIds, categoryNames(props.data, a.categoryIds)].join(' '), query.value))
  .map(app => ({ app, rule: results.value.find(r => r.appId === app.id) })))
watch(selected, async (id, _, onCleanup) => {
  let active = true
  onCleanup(() => { active = false })
  results.value = []
  error.value = ''
  if (!id) return
  loading.value = true
  try {
    const rows = await api<Preview[]>(endpoint('preview', id))
    if (active) results.value = rows
  } catch (e) {
    if (active) error.value = (e as Error).message
  } finally {
    if (active) loading.value = false
  }
}, { immediate: true })
</script>

<template>
  <div class="adm-toolbar">
    <select v-model="selected" aria-label="预览用户">
      <option v-for="u in data.users" :key="u.id" :value="u.id">{{ u.username }}{{ u.enabled ? '' : '（已禁用）' }}</option>
    </select>
    <input v-model="query" type="search" placeholder="查找应用或分组" aria-label="按应用或分组查找" />
    <button class="btn" type="button" :disabled="!user" @click="$emit('edit', selected)"><Pencil :size="15" />编辑用户</button>
  </div>
  <div v-if="user" class="adm-hint">
    <b v-if="!user.enabled">账号已停用，无法登录。 </b>
    {{ user.effective.captcha ? '需要' : '无需' }}验证码 · 密码最少 {{ user.effective.minLength }} 个字符，包含 {{ user.effective.strength }} 类字符
    <div>所属组 · {{ data.groups.filter(g => user?.groupIds.includes(g.id)).map(g => g.name).join('、') || '无' }}</div>
  </div>
  <div v-if="loading" class="adm-empty" role="status">正在计算权限…</div>
  <div v-else-if="error" class="adm-error" role="alert">{{ error }}</div>
  <p v-else-if="!filtered.length" class="adm-empty">没有匹配的应用。</p>
  <div v-else class="adm-list">
    <article v-for="{app, rule} in filtered" :key="app.id" class="adm-row">
      <div class="adm-summary">
        <AppIcon :icon="app.icon" :size="38" />
        <div>
          <h3>{{ app.name }}</h3>
          <p class="adm-muted">{{ modes[app.mode] }} · {{ app.id }}</p>
          <p class="adm-note">所属分组 · {{ categoryNames(data, app.categoryIds) }}</p>
        </div>
      </div>
      <div v-if="rule" class="decision">
        <div>
          <span class="adm-tag" :class="{ neutral: !rule.visible }">{{ rule.visible ? '显示' : '隐藏' }}</span>
          <p v-if="rule.visible && rule.visibleCategoryIds && rule.visibleCategoryIds.length < app.categoryIds.length" class="adm-note">
            仅在 {{ categoryNames(data, rule.visibleCategoryIds) }} 显示
          </p>
          <p class="adm-note">{{ rule.visibleSource }}</p>
        </div>
        <div v-if="app.mode !== 'link'">
          <span class="adm-tag" :class="{ attention: !rule.access }">{{ rule.access ? '允许访问' : '禁止访问' }}</span>
          <p class="adm-note">{{ rule.accessSource }}</p>
        </div>
        <div v-else>
          <span class="adm-tag neutral">外部应用</span><p class="adm-note">由目标应用决定</p>
        </div>
      </div>
      <span v-else class="adm-tag attention">未取得权限结果，请刷新</span>
    </article>
  </div>
  <p class="adm-muted">这里只展示门户内已保存的规则。第三方应用已有的登录会话和文件权限仍由该应用管理。</p>
</template>

<style scoped>
.decision { display: grid; grid-template-columns: 1fr 1fr; flex: 1.45 1 290px; gap: 8px }
.decision .adm-note { margin-top: 5px }
</style>
