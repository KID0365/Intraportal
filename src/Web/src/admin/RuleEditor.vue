<script setup lang="ts">
import { computed, ref } from 'vue'
import { ChevronRight, RotateCcw } from 'lucide-vue-next'
import { useConfirm } from './confirmation'
import { categoryNames, orderByPosition, present, type AdminState, type Rule } from './model'

const props = defineProps<{ data: AdminState }>()
const rules = defineModel<Rule[]>({ required: true })
const ask = useConfirm()
const query = ref('')
const entries = computed(() => [
  ...props.data.categories.slice().sort(orderByPosition).map(c => ({
    id: c.id, name: c.name, target: 'category' as const, link: false, groups: '', ids: [],
  })),
  ...props.data.apps.slice().sort(orderByPosition).map(a => ({
    id: a.id, name: a.name, target: 'app' as const, link: a.mode === 'link',
    groups: categoryNames(props.data, a.categoryIds), ids: a.categoryIds,
  })),
].filter(e => present([e.id, e.name, e.groups, ...e.ids].join(' '), query.value)))
function find(target: Rule['target'], id: string) {
  return rules.value.find(r => r.target === target && r.targetId === id)
}
function set(target: Rule['target'], targetId: string, key: 'visible' | 'access', event: Event) {
  const next: Rule = { target, targetId, visible: null, access: null, ...find(target, targetId) }
  const value = (event.target as HTMLSelectElement).value
  next[key] = value === 'null' ? null : value === 'true'
  const result = rules.value.filter(r => r.target !== target || r.targetId !== targetId)
  if (next.visible !== null || next.access !== null) result.push(next)
  rules.value = result
}
async function reset() {
  if (await ask({
    kind: 'change', title: '恢复全部权限继承？',
    message: '将清除当前编辑的 ' + rules.value.length + ' 条自定义权限规则。保存后，应用和分组权限将按继承规则生效。',
    action: '全部继承',
  })) rules.value = []
}
</script>

<template>
  <h3 class="adm-subtitle">应用权限</h3>
  <p class="adm-muted">个人设置优先于用户组。单个应用的规则适用于其全部分组，优先于分组规则。继承时，各分组分别控制显示，访问规则冲突时从严。没有明确访问规则时，访问权跟随显示。普通链接只能控制显示。</p>
  <div v-if="entries.length || query" class="adm-toolbar">
    <input v-model="query" type="search" placeholder="查找应用或分组" aria-label="查找应用权限" @keydown.enter.prevent />
    <button type="button" class="btn" :disabled="!rules.length" @click="reset"><RotateCcw :size="14" />全部继承</button>
  </div>
  <div v-if="entries.length" class="adm-rules">
    <div class="rule-title"><span>入口</span><span>显示</span><span>访问</span></div>
    <div v-for="entry in entries" :key="entry.target + entry.id" :class="entry.target === 'app' ? 'rule-app' : 'rule-category'">
      <span v-if="entry.target === 'app'">
        <ChevronRight :size="13" aria-hidden="true" />
        <span>{{ entry.name }}<small class="adm-note">{{ entry.groups }}</small></span>
      </span>
      <span v-else>{{ entry.name }}<small class="adm-note">应用分组</small></span>
      <select v-for="k in (['visible', 'access'] as const)" :key="k" :value="String(find(entry.target, entry.id)?.[k] ?? null)"
              :aria-label="entry.name + (k === 'visible' ? '显示' : '访问')" :disabled="entry.link && k === 'access'" @change="set(entry.target, entry.id, k, $event)">
        <option value="null">{{ entry.link && k === 'access' ? '外部' : '继承' }}</option>
        <option value="true">{{ k === 'visible' ? '显示' : '允许' }}</option>
        <option value="false">{{ k === 'visible' ? '隐藏' : '禁止' }}</option>
      </select>
    </div>
  </div>
  <p v-else class="adm-muted">{{ query ? '没有匹配的应用或分组。' : '创建应用分组后即可设置权限。' }}</p>
</template>

<style scoped>
.adm-rules { display: grid }
.adm-rules > div { display: grid; align-items: center; grid-template-columns: 1fr minmax(64px, 23%) minmax(64px, 23%); padding: 6px; gap: 6px; font-size: 13px }
.adm-rules > div > span { overflow-wrap: anywhere; min-width: 0 }
.adm-rules .rule-app > span { display: flex; align-items: center; gap: 3px }
.adm-rules small { display: block }
.adm-rules .rule-app span svg { flex: none }
.adm-rules .rule-title { color: var(--muted) }
.adm-rules .rule-category { background: var(--accent-soft); border-radius: 9px; font-weight: 600 }
.portal-admin .adm-rules select { min-height: 36px; padding: 6px 4px; font-size: 13px }
</style>
