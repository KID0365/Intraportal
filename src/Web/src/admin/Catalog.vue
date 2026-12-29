<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ArrowDownUp, Network, Pencil, Plus, RotateCcw, Trash2 } from 'lucide-vue-next'
import AppIcon from '../AppIcon.vue'
import AppOrderList from '../AppOrderList.vue'
import { api, notify } from '../api'
import { orderByIds } from '../types'
import AdminSheet from './AdminSheet.vue'
import { useConfirm } from './confirmation'
import AssetField from './AssetField.vue'
import { categoryNames, clone, endpoint, modes, present, saveRecord, type AdminState, type Category, type Entry } from './model'

const props = defineProps<{ data: AdminState; kind: 'categories' | 'apps'; selectedId: string }>()
const emit = defineEmits<{ saved: []; go: [tab: 'apps' | 'categories' | 'clients' | 'proxy', id?: string] }>()
const apps = computed(() => props.kind === 'apps')
const noun = computed(() => apps.value ? '应用' : '应用分组')
const query = ref('')
const filter = ref('')
const items = computed(() => {
  if (!apps.value) return props.data.categories.filter(c => present(c.name + ' ' + c.id, query.value))
  return props.data.apps.filter(a => (!filter.value || a.categoryIds.includes(filter.value))
    && present([a.name, a.id, a.url, a.remark, modes[a.mode], ...a.categoryIds, categoryNames(props.data, a.categoryIds)].join(' '), query.value))
})
const openSheet = ref(false)
const ask = useConfirm()
const error = ref('')
const id = ref('')
const busy = ref(false)
const uploading = ref(false)
const original = ref('')
const draft = ref<Entry>(empty())
function empty(): Entry {
  const categoryId = filter.value || props.data.categories[0]?.id || ''
  return {
    id: '', icon: apps.value ? 'box' : 'folder', name: '', remark: '', url: '', mode: 'link',
    order: 0, guest: false, visible: false,
    categoryId, categoryIds: categoryId ? [categoryId] : [], upstreamUrl: '', header: 'X-Remote-User',
  }
}
function open(item?: Category | Entry) {
  draft.value = { ...empty(), ...(item && clone(item)) }
  id.value = item?.id ?? ''
  original.value = JSON.stringify(draft.value)
  error.value = ''
  openSheet.value = true
}
onMounted(() => {
  if (!props.selectedId) return
  const item = items.value.find(x => x.id === props.selectedId)
  if (item) open(item)
})
const categoryApps = (key: string) => props.data.apps.filter(a => a.categoryIds.includes(key))
const ordering = ref<Category | 'groups'>()
const orderDraft = ref<string[]>([])
const initialOrder = computed(() => ordering.value === 'groups'
  ? props.data.categories.map(c => c.id) : ordering.value?.appOrder ?? [])
const ordered = computed<(Category | Entry)[]>(() => {
  if (!ordering.value) return []
  const items = ordering.value === 'groups' ? props.data.categories : categoryApps(ordering.value.id)
  return orderByIds<Category | Entry>(items, orderDraft.value)
})
const orderDirty = computed(() => JSON.stringify(orderDraft.value) !== JSON.stringify(initialOrder.value))

function openOrder(category: Category | 'groups') {
  ordering.value = category
  orderDraft.value = [...initialOrder.value]
  error.value = ''
}
async function saveOrder() {
  if (busy.value || !ordering.value) return
  if (!orderDirty.value) {
    ordering.value = undefined
    return
  }
  busy.value = true
  error.value = ''
  try {
    const path = ordering.value === 'groups' ? endpoint('category-order') : endpoint('categories', ordering.value.id) + '/order'
    await api(path, {
      method: 'PUT', body: JSON.stringify({ order: orderDraft.value }),
    })
    notify(ordering.value === 'groups' ? '分组顺序已保存' : '组内应用默认顺序已保存', 'success')
    ordering.value = undefined
    emit('saved')
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    busy.value = false
  }
}

const selected = computed(() => props.data.categories.filter(c => draft.value.categoryIds.includes(c.id)))
function inherited(key: 'guest' | 'visible') {
  if (!selected.value.length) return '继承应用分组'
  const count = selected.value.filter(c => c[key]).length
  return '继承应用分组（' + (count === 0 ? '隐藏' : count === selected.value.length ? '显示' : '部分显示') + '）'
}
function guestVisible(item: Category | Entry) {
  if (!('categoryIds' in item) || item.guest != null) return item.guest
  return props.data.categories.some(c => c.guest && item.categoryIds.includes(c.id) && (!filter.value || c.id === filter.value))
}
const current = computed(() => apps.value && id.value ? props.data.apps.find(a => a.id === id.value) : undefined)
const dirty = computed(() => JSON.stringify(draft.value) !== original.value)

async function save() {
  if (busy.value || uploading.value) return
  const d = draft.value
  if (apps.value && !d.categoryIds.length) {
    error.value = '请至少选择一个应用分组'
    return
  }
  if (current.value && current.value.mode !== 'link' && d.mode !== current.value.mode && !await ask({
    kind: 'change', title: '更改认证方式？', subject: d.name,
    detail: modes[current.value.mode] + ' → ' + modes[d.mode],
    message: '请同步更新反向代理和目标应用的配置，以免影响登录。', action: '保存更改',
  })) return
  const record = apps.value ? { ...d, categoryId: d.categoryIds[0] }
    : { name: d.name, icon: d.icon, id: d.id, guest: d.guest, visible: d.visible, order: d.order }
  busy.value = true
  error.value = ''
  try {
    await saveRecord(props.kind, id.value, record)
    openSheet.value = false
    notify(noun.value + '已保存', 'success')
    emit('saved')
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    busy.value = false
  }
}
async function remove(item: Category | Entry) {
  if (!apps.value && categoryApps(item.id).length) {
    notify('请先编辑所属应用，取消勾选此分组。每个应用至少需要一个分组。', 'error')
    return
  }
  if (busy.value || !await ask({
    kind: 'delete', title: '删除' + noun.value + '？', subject: item.name, detail: item.id,
    message: apps.value ? '该应用关联的个人设置、权限和客户端将一并删除。请另行处理外部代理配置。'
      : '该分组的权限设置将一并删除。此操作无法撤销。',
    action: '删除' + noun.value,
  })) return
  busy.value = true
  try {
    await api(endpoint(props.kind, item.id), { method: 'DELETE' })
    emit('saved')
    notify('已删除' + noun.value, 'success')
  } catch (e) {
    notify((e as Error).message, 'error')
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div v-if="apps && data.categories.length === 0" class="adm-empty">
    <p>请先创建一个应用分组。</p><br />
    <button class="btn primary" type="button" @click="emit('go','categories')">管理应用分组</button>
  </div>
  <template v-else>
    <div class="adm-toolbar">
      <input v-model="query" type="search" :placeholder="apps ? '名称、标识、地址、分组或备注' : '分组名称或标识'" :aria-label="'查找' + noun" />
      <select v-if="apps" v-model="filter" aria-label="筛选应用分组">
        <option value="">全部应用分组</option>
        <option v-for="c in data.categories" :key="c.id" :value="c.id">{{ c.name }}</option>
      </select>
      <button v-else type="button" class="btn group-sort" :disabled="busy || data.categories.length < 2" @click="openOrder('groups')">
        <ArrowDownUp :size="16" />分组排序
      </button>
      <button type="button" class="btn primary" @click="open()"><Plus :size="16" />新增{{ noun }}</button>
    </div>
    <div v-if="items.length" class="adm-list">
      <article v-for="item in items" :key="item.id" class="adm-row">
        <div class="adm-summary">
          <AppIcon :icon="item.icon" :size="42" />
          <div>
            <div class="adm-inline">
              <h3>{{ item.name }}</h3>
              <span v-if="'mode' in item" class="adm-tag">{{ modes[item.mode] }}</span>
              <span v-else class="adm-tag">{{ categoryApps(item.id).length }} 个应用</span>
              <span v-if="guestVisible(item)" class="adm-tag neutral">访客可见</span>
            </div>
            <p class="adm-muted">
              {{ item.id }} · 排序 {{ item.order }}
              <template v-if="'categoryIds' in item"> · {{ categoryNames(data, item.categoryIds) }}</template>
              <template v-else> · 登录后默认{{ item.visible ? '显示' : '隐藏' }}</template>
            </p>
            <p v-if="'url' in item" class="adm-muted">{{ item.url }}</p>
            <p v-if="'remark' in item && item.remark" class="adm-muted remark-preview">备注 · {{ item.remark }}</p>
          </div>
        </div>
        <div class="adm-actions">
          <template v-if="'mode' in item">
            <button v-if="item.mode === 'oidc'" type="button" class="btn" @click="emit('go', 'clients', item.id)">客户端</button>
            <button type="button" class="btn" @click="emit('go', 'proxy', item.id)"><Network :size="15" />代理</button>
          </template>
          <button v-else type="button" class="btn" :disabled="busy || !categoryApps(item.id).length" @click="openOrder(item)">
            <ArrowDownUp :size="15" />应用排序
          </button>
          <button type="button" class="btn" @click="open(item)"><Pencil :size="14" />编辑</button>
          <button type="button" class="icon-btn adm-delete" :disabled="busy" :aria-label="'删除' + item.name" title="删除" @click="remove(item)"><Trash2 :size="16" /></button>
        </div>
      </article>
    </div>
    <p v-else class="adm-empty">{{ query || filter ? '没有符合条件的结果。' : '暂无' + noun + '。' }}</p>
  </template>
  <AdminSheet v-if="ordering" :title="ordering === 'groups' ? '分组排序' : ordering.name + ' · 应用排序'" :busy="busy" :error="error" :dirty="orderDirty"
              @close="ordering = undefined" @submit="saveOrder">
    <div class="adm-stack">
      <p v-if="ordering === 'groups'" class="adm-muted">拖动手柄或点击上下箭头，调整主页上的分组顺序。保存后所有分组的排序值从 1 开始重新编号，组内应用顺序和显示权限保持不变。</p>
      <template v-else>
        <p class="adm-muted">拖动手柄或点击上下箭头，设置本组的默认顺序。列表包含隐藏应用，排序不影响显示权限、其他分组或用户已保存的个人顺序。</p>
        <div class="adm-toolbar">
          <span class="adm-tag" aria-live="polite">{{ orderDraft.length ? '手动排序' : '按应用排序值' }}</span>
          <button type="button" class="btn" :disabled="busy || !orderDraft.length" @click="orderDraft = []">
            <RotateCcw :size="15" />恢复按排序值
          </button>
        </div>
      </template>
      <AppOrderList :apps="ordered" :disabled="busy" @reorder="orderDraft = $event">
        <template #subtitle="{ app }">
          <br /><small class="adm-note">{{ app.id }} · {{ ordering === 'groups' ? categoryApps(app.id).length + ' 个应用' : '排序值 ' + app.order }}</small>
        </template>
      </AppOrderList>
    </div>
  </AdminSheet>
  <AdminSheet v-if="openSheet" :title="(id ? '编辑' : '新增') + noun" :wide="apps" :busy="busy || uploading" :error="error" :dirty="dirty" @close="openSheet = false" @submit="save">
    <div class="adm-stack" :class="{ 'app-columns': apps }">
      <div class="adm-stack">
        <h3 v-if="apps" class="field-title">基本信息</h3>
        <div class="adm-grid">
          <label class="adm-field">{{ noun }}名称<input v-model.trim="draft.name" required maxlength="80" :placeholder="apps ? '例如 家庭影院' : '例如 影音与生活'" /></label>
          <label class="adm-field">内部标识
            <input v-model.trim="draft.id" :disabled="!!id" required maxlength="64" pattern="[A-Za-z0-9_\-]{1,64}" :placeholder="apps ? 'jellyfin' : 'media'" />
            <small>字母、数字、短横线或下划线，创建后固定。</small>
          </label>
        </div>
        <fieldset v-if="apps" class="category-picker" aria-describedby="group-instruction">
          <legend>所属应用分组</legend>
          <div class="category-choices">
            <label v-for="(c, index) in data.categories" :key="c.id" :class="{ chosen: draft.categoryIds.includes(c.id) }">
              <input v-model="draft.categoryIds" type="checkbox" :value="c.id" :required="!draft.categoryIds.length && index === 0" />
              <AppIcon :icon="c.icon || 'folder'" :size="17" plain />
              <span>{{ c.name }}</span>
            </label>
          </div>
          <p id="group-instruction" class="adm-note" :class="{ invalid: !draft.categoryIds.length }" aria-live="polite">
            {{ draft.categoryIds.length ? '已选 ' + draft.categoryIds.length + ' 个分组，平铺模式下只显示一次。' : '请至少选择一个应用分组。' }}
          </p>
        </fieldset>
        <div class="adm-stack" :class="{ 'app-details': apps }">
          <label class="adm-field">排序值<input v-model.number="draft.order" type="number" required step="1" min="-2147483648" max="2147483647" />
            <small>{{ apps ? '数值小的靠前，适用于平铺和未手动排序的分组。' : '数值小的分组靠前。组内顺序可在“应用排序”中调整。' }}</small>
          </label>
          <AssetField v-model="draft.icon" :label="noun + '图标'" @uploading="uploading = $event" />
        </div>
        <div v-if="apps" class="adm-field">
          <div class="remark-heading">
            <label for="app-remark">备注</label>
            <span id="remark-hint" class="adm-note">仅管理员可见 · {{ draft.remark.length }} / 1000</span>
          </div>
          <textarea id="app-remark" v-model="draft.remark" rows="2" maxlength="1000"
                    aria-describedby="remark-hint" placeholder="可选，记录应用用途、设备位置或维护说明"></textarea>
        </div>
      </div>
      <div class="adm-stack">
        <template v-if="apps">
          <h3 class="adm-subtitle access-title">应用接入</h3>
          <label class="adm-field">入口网址
            <input v-model.trim="draft.url" type="url" required maxlength="2048" placeholder="https://files.example.com/" />
            <small>使用浏览器实际打开的网址，包含需要的端口和路径。</small>
          </label>
          <label class="adm-field">认证方式
            <select v-model="draft.mode"><option v-for="(label, key) in modes" :key="key" :value="key">{{ label }}</option></select>
          </label>
          <p v-if="draft.mode === 'oidc'" class="adm-hint">请使用 HTTPS。保存后在“OIDC 客户端”登记应用提供的回调地址，并在目标应用中配置单点登录。</p>
          <p v-else-if="draft.mode === 'proxy'" class="adm-hint">保存后到“反向代理”复制配置。禁止用户直连后端，目标应用须信任代理身份头才能免输密码。</p>
          <p v-else class="adm-hint">普通链接仅控制入口展示，是否登录由目标应用决定。</p>
          <label class="adm-field">后端服务地址{{ draft.mode === 'proxy' ? '' : '（生成代理配置时填写）' }}
            <input v-model.trim="draft.upstreamUrl" type="url" maxlength="2048" :required="draft.mode === 'proxy'" placeholder="http://filebrowser:80" />
          </label>
          <label v-if="draft.mode === 'proxy'" class="adm-field">身份请求头
            <input v-model.trim="draft.header" maxlength="63" placeholder="X-Remote-User" />
            <small>目标应用读取用户名的请求头，须与反向代理一致。</small>
          </label>
        </template>
        <h3 class="adm-subtitle">主页默认显示</h3>
        <div class="adm-grid">
          <label v-for="k in (['guest', 'visible'] as const)" :key="k" class="adm-field">{{ k === 'guest' ? '访客' : '已登录用户' }}
            <select v-model="draft[k]">
              <option v-if="apps" :value="null">{{ inherited(k) }}</option>
              <option :value="true">显示</option><option :value="false">隐藏</option>
            </select>
          </label>
        </div>
        <p v-if="apps && selected.length > 1" class="adm-muted">选择继承时，各分组分别决定显示或隐藏。直接设置显示或隐藏会作用于此应用所属的所有分组。</p>
        <p class="adm-muted">访客可见的受保护入口仍需认证。前往“用户”或“用户组”设置单独权限。</p>
      </div>
    </div>
  </AdminSheet>
</template>

<style scoped>
@container admin (min-width: 480px) {
  .group-sort { margin-left: auto }
}
.field-title { display: none }
.remark-heading { display: flex; justify-content: space-between; align-items: baseline; gap: 8px; flex-wrap: wrap }
.remark-preview { display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden }
@media (min-width: 1120px) {
  .app-details.adm-stack { grid-template-columns: minmax(0, 2fr) minmax(0, 3fr); align-items: start }
}
@media (min-width: 980px) {
  .app-columns.adm-stack { grid-template-columns: repeat(2, minmax(0, 1fr)); align-items: start; column-gap: clamp(20px, 3vw, 52px) }
  .field-title { display: block }
  .adm-subtitle.access-title { padding-top: 0; border-top: 0 }
}
@media (min-width: 980px) and (max-height: 820px) {
  .app-columns > .adm-stack { gap: 13px }
}
.category-picker { border: 0; margin: 0; padding: 0 }
.category-picker legend { font-size: 13px; font-weight: 550; padding: 0 }
.category-choices { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 155px), 1fr)); gap: 8px; margin: 8px 0 }
.category-choices label { display: flex; align-items: center; gap: 8px; min-height: 44px; padding: 8px 11px; cursor: pointer; border-radius: 10px; border: 1px solid var(--line); overflow-wrap: anywhere }
.category-choices label.chosen { background: var(--accent-soft); color: var(--accent-text); border-color: var(--accent) }
.category-picker .invalid { color: var(--danger) }
</style>
