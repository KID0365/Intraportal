<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { Pencil, Plus, ShieldCheck, Trash2, UsersRound } from 'lucide-vue-next'
import { api, notify } from '../api'
import AdminSheet from './AdminSheet.vue'
import PasswordField from '../PasswordField.vue'
import { useConfirm } from './confirmation'
import RuleEditor from './RuleEditor.vue'
import { clone, endpoint, present, saveRecord, type AdminState, type Member, type UserGroup } from './model'

const props = defineProps<{ kind: 'users' | 'groups'; data: AdminState; ownId: string; selectedId: string }>()
const emit = defineEmits<{ saved: []; preview: [id: string]; member: [id: string] }>()
const isUser = computed(() => props.kind === 'users')
const noun = computed(() => isUser.value ? '用户' : '用户组')
const query = ref('')
const filterGroup = ref('')
const editing = ref(false)
const ask = useConfirm()
const id = ref('')
const busy = ref(false)
const error = ref('')
const original = ref('')
const items = computed(() => {
  if (!isUser.value) return props.data.groups.filter(g => present(g.name + ' ' + g.description, query.value))
  return props.data.users.filter(u => (!filterGroup.value || u.groupIds.includes(filterGroup.value))
    && present(u.username + ' ' + (u.email ?? ''), query.value))
})
const groupMembers = (groupId: string) => props.data.users.filter(user => user.groupIds.includes(groupId))
const groupNames = (user: Member) => props.data.groups.filter(g => user.groupIds.includes(g.id)).map(g => g.name).join('、')
function empty() {
  return {
    id: '', username: '', password: '', email: '', name: '', description: '', groupIds: [] as string[],
    captcha: null as boolean | null, minLength: null as number | null | '', strength: null as number | null,
    rules: [] as Member['rules'], isAdmin: false, enabled: true, expiresOn: '',
  }
}
const draft = ref(empty())
const self = computed(() => isUser.value && id.value === props.ownId)
const current = computed(() => props.data.users.find(u => u.id === id.value))
const dirty = computed(() => JSON.stringify(draft.value) !== original.value)
const policy = computed(() => {
  const d = draft.value
  const groups = props.data.groups.filter(g => d.groupIds.includes(g.id))
  const min = groups.flatMap(g => g.minLength == null ? [] : [g.minLength])
  const strength = groups.flatMap(g => g.strength == null ? [] : [g.strength])
  return {
    captcha: d.captcha ?? groups.some(g => g.captcha),
    minLength: d.minLength || (min.length ? Math.max(...min) : 8),
    strength: d.strength ?? (strength.length ? Math.max(...strength) : 2),
  }
})
function open(item?: Member | UserGroup) {
  id.value = item?.id || ''
  const next = empty()
  if (item) {
    const copy = clone(item)
    next.id = copy.id
    next.captcha = copy.captcha
    next.strength = copy.strength
    next.minLength = copy.minLength
    next.rules = copy.rules
    if ('username' in copy) {
      next.username = copy.username
      next.email = copy.email || ''
      next.isAdmin = copy.isAdmin
      next.enabled = copy.enabled
      next.expiresOn = copy.expiresOn || ''
      next.groupIds = copy.groupIds
    } else {
      next.name = copy.name
      next.description = copy.description
    }
  }
  draft.value = next
  original.value = JSON.stringify(next)
  error.value = ''
  editing.value = true
}
onMounted(() => {
  if (props.selectedId) {
    const item = items.value.find(u => u.id === props.selectedId)
    if (item) open(item)
  }
})
async function save() {
  if (busy.value) return
  const d = draft.value
  const base = { id: d.id, captcha: d.captcha, minLength: d.minLength === '' ? null : d.minLength, strength: d.strength, rules: d.rules }
  const body = isUser.value ? {
    ...base, username: d.username.trim(), email: d.email.trim() || null, groupIds: d.groupIds,
    enabled: d.enabled, isAdmin: d.isAdmin, expiresOn: d.expiresOn || null, password: d.password || undefined,
  } : { ...base, name: d.name.trim(), description: d.description.trim() }
  if (isUser.value && id.value && d.username !== current.value?.username && !await ask({
    kind: 'change', title: '更改用户名？', subject: current.value?.username + ' → ' + d.username,
    message: '使用用户名匹配账号的第三方应用可能无法识别新名称。', action: '更改用户名',
  })) return
  if (id.value && d.password && !await ask({
    kind: 'credential', title: '重置用户密码？', subject: d.username,
    message: '保存后旧密码将立即失效。下次登录需要使用新密码。', action: '重置密码',
  })) return
  busy.value = true
  error.value = ''
  try {
    await saveRecord(props.kind, id.value, body)
    notify(noun.value + '已保存', 'success')
    close()
    emit('saved')
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    busy.value = false
  }
}
function close() {
  editing.value = false
  draft.value = empty()
  original.value = ''
}
async function remove(item: Member | UserGroup) {
  const label = 'username' in item ? item.username : item.name
  if (busy.value || !await ask({
    kind: 'delete', title: '删除' + noun.value + '？', subject: label,
    message: isUser.value ? '该账号的权限和个人桌面设置将一并删除。此操作无法撤销。'
      : '该用户组的权限和登录策略将一并删除。此操作无法撤销。',
    action: '删除' + noun.value,
  })) return
  busy.value = true
  try {
    await api(endpoint(props.kind, item.id), { method: 'DELETE' })
    notify('已删除' + noun.value, 'success')
    emit('saved')
  } catch (e) {
    notify((e as Error).message, 'error')
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="adm-toolbar">
    <input v-model="query" type="search" :aria-label="'查找' + noun" :placeholder="isUser ? '用户名或邮箱' : '用户组名称或说明'" />
    <select v-if="isUser && data.groups.length" v-model="filterGroup" aria-label="按用户组筛选">
      <option value="">全部用户组</option>
      <option v-for="g in data.groups" :key="g.id" :value="g.id">{{ g.name }}</option>
    </select>
    <button type="button" class="btn primary" @click="open()"><Plus :size="16" />新增{{ noun }}</button>
  </div>
  <div v-if="items.length" class="adm-list">
    <article v-for="item in items" :key="item.id" class="adm-row">
      <template v-if="'username' in item">
        <div class="adm-summary">
          <span class="adm-identity">{{ Array.from(item.username)[0]?.toUpperCase() }}</span>
          <div>
            <div class="adm-inline">
              <h3>{{ item.username }}</h3>
              <span v-if="ownId === item.id" class="adm-tag neutral">本人</span>
              <span v-if="item.isAdmin" class="adm-tag">管理员</span>
              <span v-if="!item.enabled" class="adm-tag attention">已禁用</span>
              <span v-if="item.effective.captcha" class="adm-tag neutral">验证码</span>
            </div>
            <p v-if="item.email" class="adm-muted">{{ item.email }}</p>
            <p class="adm-muted">{{ groupNames(item) || '未加入用户组' }} · {{ item.expiresOn ? '有效期至 ' + item.expiresOn : '长期有效' }}</p>
          </div>
        </div>
      </template>
      <template v-else>
        <div class="adm-summary">
          <span class="adm-identity"><UsersRound :size="20" /></span>
          <div>
            <div class="adm-inline"><h3>{{ item.name }}</h3><span class="adm-tag">{{ groupMembers(item.id).length }} 名成员</span></div>
            <p v-if="item.description" class="adm-muted">{{ item.description }}</p>
            <p class="adm-muted">{{ item.rules.length }} 条应用规则 · {{ item.captcha === null ? '验证码未指定' : item.captcha ? '需要验证码' : '无需验证码' }}</p>
          </div>
        </div>
      </template>
      <div class="adm-actions">
        <button v-if="isUser" type="button" class="btn" @click="emit('preview', item.id)"><ShieldCheck :size="15" />权限</button>
        <button type="button" class="btn" @click="open(item)"><Pencil :size="14" />编辑</button>
        <button class="icon-btn adm-delete" type="button" :disabled="busy || (isUser && item.id === ownId)"
                :aria-label="'删除' + ('username' in item ? item.username : item.name)" :title="isUser && ownId === item.id ? '不能删除自己' : '删除'" @click="remove(item)">
          <Trash2 :size="16" />
        </button>
      </div>
    </article>
  </div>
  <p v-else class="adm-empty">{{ query || filterGroup ? '没有符合条件的结果。' : '暂无' + noun + '。' }}</p>
  <AdminSheet v-if="editing" :title="(id ? '编辑' : '新增') + noun" :busy="busy" :error="error" :dirty="dirty" @close="close" @submit="save">
    <div class="adm-stack">
      <template v-if="isUser">
        <div class="adm-grid">
          <label class="adm-field">用户名<input v-model.trim="draft.username" maxlength="64" required autocomplete="off" /></label>
          <label class="adm-field">邮箱（选填）<input v-model.trim="draft.email" type="email" maxlength="254" autocomplete="off" /></label>
        </div>
        <div class="adm-grid">
          <PasswordField v-model="draft.password" :label="id ? '重置密码' : '初始密码'"
                         :note="id ? '（留空保留原密码）' : ''" :required="!id" :minlength="policy.minLength" autocomplete="new-password" />
          <label class="adm-field">有效截止日期（可留空）<input v-model="draft.expiresOn" type="date" /><small>{{ data.site.timeZone }} 当天结束后自动禁用</small></label>
        </div>
        <div class="adm-inline">
          <label class="adm-check"><input v-model="draft.enabled" type="checkbox" :disabled="self" />启用账号</label>
          <label class="adm-check"><input v-model="draft.isAdmin" type="checkbox" :disabled="self" />管理员</label>
          <small v-if="self" class="adm-note">不能自行降级或禁用本人账号</small>
        </div>
        <div>
          <h4>所属用户组</h4>
          <div v-if="data.groups.length" class="adm-inline">
            <label v-for="g in data.groups" :key="g.id" class="adm-check"><input v-model="draft.groupIds" type="checkbox" :value="g.id" />{{ g.name }}</label>
          </div>
          <p v-else class="adm-muted">暂无用户组，可先保存账号。</p>
        </div>
      </template>
      <template v-else>
        <label class="adm-field">用户组名称<input v-model.trim="draft.name" maxlength="80" required /></label>
        <label class="adm-field">说明<textarea v-model="draft.description" maxlength="1000" rows="2" placeholder="哪些人使用这组权限" /></label>
        <div v-if="id">
          <h4>当前成员</h4>
          <div class="adm-inline">
            <button v-for="u in groupMembers(id)" :key="u.id" type="button" class="btn" :disabled="dirty || busy" @click="emit('member', u.id)">{{ u.username }}</button>
          </div>
          <p class="adm-muted">编辑用户可变更成员。删除用户组前，请先移出全部成员。</p>
        </div>
      </template>
      <h3 class="adm-subtitle">登录要求</h3>
      <label class="adm-field">图形验证码
        <select v-model="draft.captcha">
          <option :value="null">{{ isUser ? '继承用户组' : '未指定' }}</option>
          <option :value="true">开启</option><option :value="false">关闭</option>
        </select>
      </label>
      <div class="adm-grid">
        <label class="adm-field">密码最少字符数
          <input v-model.number="draft.minLength" type="number" min="4" max="128" :placeholder="isUser ? '留空继承' : '未指定'" />
          <small>可设为 4 到 128 个字符</small>
        </label>
        <label class="adm-field">密码强度
          <select v-model="draft.strength">
            <option :value="null">{{ isUser ? '继承用户组' : '未指定' }}</option>
            <option v-for="n in 4" :key="n" :value="n">至少 {{ n }} 类</option>
          </select>
          <small>大写、小写、数字和符号</small>
        </label>
      </div>
      <p v-if="isUser" class="adm-hint">当前选择下，{{ policy.captcha ? '需要' : '无需' }}验证码，密码至少 {{ policy.minLength }} 个字符且包含 {{ policy.strength }} 类字符。</p>
      <p v-else class="adm-hint">同一用户加入多个组时，组策略冲突从严。个人明确设置可覆盖用户组要求。</p>
      <RuleEditor v-model="draft.rules" :data="data" />
    </div>
  </AdminSheet>
</template>
