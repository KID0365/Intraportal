<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { Save } from 'lucide-vue-next'
import { api, notify } from '../api'
import { basePath } from '../paths'
import { themes } from '../types'
import { clone, endpoint, type Site } from './model'
import AssetField from './AssetField.vue'
import { useConfirm } from './confirmation'

const props = defineProps<{ site: Site }>()
const emit = defineEmits<{ saved: []; dirty: [state: boolean] }>()
const draft = ref(clone(props.site))
const ask = useConfirm()
const busy = ref(false)
const uploading = ref(0)
const error = ref('')
const dirty = computed(() => JSON.stringify(draft.value) !== JSON.stringify(props.site))
watch(dirty, v => emit('dirty', v))
watch(() => props.site, v => { draft.value = clone(v) })
function upload(change: boolean) {
  uploading.value += change ? 1 : -1
}
function reset() {
  draft.value = clone(props.site)
  error.value = ''
}
async function save() {
  if (uploading.value || busy.value) return
  if (props.site.publicUrl !== draft.value.publicUrl && !await ask({
    kind: 'change', title: '更改门户公开地址？', subject: draft.value.publicUrl,
    message: '保存后，请同步更新外部反向代理和所有 OIDC 客户端的签发者地址。', action: '保存新地址',
  })) return
  error.value = ''
  busy.value = true
  try {
    await api(endpoint('site'), { method: 'PUT', body: JSON.stringify(draft.value) })
    notify('站点设置已保存', 'success')
    emit('saved')
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <form class="adm-stack" @submit.prevent="save">
    <div class="adm-grid">
      <label class="adm-field">站点名称<input v-model.trim="draft.name" required maxlength="80" /></label>
      <label class="adm-field">站点时区<input v-model.trim="draft.timeZone" required placeholder="Asia/Shanghai" list="adm-zones" /></label>
      <datalist id="adm-zones">
        <option v-for="tz in ['Asia/Shanghai','Asia/Hong_Kong','Asia/Taipei','Asia/Tokyo','Asia/Singapore','Europe/London','America/New_York','America/Los_Angeles','UTC']" :key="tz" :value="tz" />
      </datalist>
    </div>
    <div class="adm-grid">
      <label class="adm-field">门户公开地址
        <input v-model.trim="draft.publicUrl" required type="url" placeholder="https://home.example.com" maxlength="2048" />
        <small>浏览器使用的根地址，不含子路径。OIDC 使用 HTTPS。</small>
      </label>
      <label class="adm-field">反代访问门户的内部地址
        <input v-model.trim="draft.proxyUrl" required type="url" placeholder="http://portal:8080" maxlength="2048" />
        <small>Nginx 或 NPM 能访问到的门户根地址，不含子路径。</small>
      </label>
    </div>
    <p v-if="basePath" class="adm-hint">门户会为这两个地址自动添加路径前缀 {{ basePath }}。如在 settings.json 中更改前缀，请重启门户，更新 OIDC 签发者地址并重新生成代理配置。</p>
    <p v-if="draft.publicUrl && !draft.publicUrl.toLowerCase().startsWith('https://')" class="adm-hint">当前门户使用 HTTP。接入标准 OIDC 前请在反向代理设置证书，并填写 HTTPS 公开地址。</p>
    <h3 class="adm-subtitle">站点外观</h3>
    <AssetField v-model="draft.logo" label="站点图标" @uploading="upload" />
    <div class="adm-grid">
      <label class="adm-field">默认皮肤<select v-model="draft.theme">
        <option v-for="theme in themes" :key="theme.id" :value="theme.id">{{ theme.name }}</option>
      </select></label>
      <label class="adm-field">默认布局<select v-model="draft.layout">
        <option value="grid">分组</option><option value="rows">平铺</option>
      </select></label>
    </div>
    <p class="adm-muted">分组模式只显示选中的一组应用，平铺模式显示全部可见应用。手机默认按分组显示，切换至桌面版网页后可使用平铺。</p>
    <AssetField v-model="draft.loginBackground" v-model:mode="draft.loginBackgroundMode" label="登录页默认背景" background @uploading="upload" />
    <AssetField v-model="draft.homeBackground" v-model:mode="draft.homeBackgroundMode" label="主页默认背景" background @uploading="upload" />
    <p class="adm-muted">默认外观适用于访客和未自定义的账号。支持不超过 5 MB 的 PNG、JPEG、GIF 或 WebP。HTTPS 页面可能无法显示 HTTP 图片。</p>
    <div v-if="error" class="adm-error" role="alert">{{ error }}</div>
    <div class="adm-actions">
      <button type="button" class="btn" :disabled="!dirty || busy || uploading > 0" @click="reset">撤销更改</button>
      <button type="submit" class="btn primary" :disabled="!dirty || busy || uploading > 0"><Save :size="16" />{{ busy ? '保存中…' : '保存设置' }}</button>
    </div>
  </form>
</template>
