<script setup lang="ts">
import { computed, ref } from 'vue'
import { ChevronDown, ImagePlus, Maximize2, Upload, X } from 'lucide-vue-next'
import AppIcon from '../AppIcon.vue'
import Landscape from '../Landscape.vue'
import { uploadImage } from '../api'
import { imageSource } from '../paths'
import { iconNames } from '../icons'
import { backgroundModes, resolveBackground, usableImage, type BackgroundMode } from '../types'

const props = defineProps<{ label: string; background?: boolean; siteSrc?: string; siteMode?: BackgroundMode }>()
const value = defineModel<string>({ required: true })
const mode = defineModel<BackgroundMode|''>('mode')
const picture = computed(() => resolveBackground(value.value,mode.value,props.siteSrc,props.siteMode))
const inherit = computed(() => props.siteSrc !== undefined && !value.value)
const selection = computed({
  get: () => inherit.value ? mode.value || '' : picture.value.mode,
  set: (next:BackgroundMode|'') => { mode.value = next },
})
const preview = ref<HTMLDialogElement>()
const previewing = ref(false)
function openPreview() {
  previewing.value = true
  preview.value?.showModal()
}
function edited(text:string) {
  error.value = ''
  if (props.background && !text.trim() && props.siteSrc !== undefined) mode.value = ''
}
const emit = defineEmits<{ uploading: [busy: boolean] }>()
const opened = ref(false)
const busy = ref(false)
const error = ref('')
const query = ref('')
const fileInput = ref<HTMLInputElement>()
const symbols = computed(() => iconNames.filter(icon => icon.toLowerCase().includes(query.value.trim().toLowerCase())))
async function upload(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  if (!file || busy.value) return
  input.value = ''
  error.value = ''
  busy.value = true
  emit('uploading', true)
  try {
    value.value = await uploadImage(file, props.background ? 'background' : 'icon')
    opened.value = false
  } catch (e) {
    error.value = (e as Error).message
  } finally {
    busy.value = false
    emit('uploading', false)
  }
}
</script>

<template>
  <div class="adm-asset">
    <span>{{ label }}</span>
    <div class="adm-asset-line">
      <button v-if="background" type="button" class="adm-asset-preview" :disabled="!usableImage(picture.src)"
              :aria-label="'预览'+label" title="全屏预览" @click="openPreview">
        <template v-if="usableImage(picture.src)">
          <img :src="imageSource(picture.src)" alt="" referrerpolicy="no-referrer" />
          <Maximize2 :size="17" class="expand"/>
        </template>
        <ImagePlus v-else :size="20" />
      </button>
      <AppIcon v-else :icon="value || 'box'" :size="42" />
      <input v-model.trim="value" :aria-label="label" :placeholder="background ? '使用默认背景或输入图片地址' : '内置图标名或图片地址'"
             :disabled="busy" @input="edited(($event.target as HTMLInputElement).value)" />
      <button v-if="value" class="icon-btn" type="button" :aria-label="'清除' + label" :disabled="busy" @click="value = ''; edited('')">
        <X :size="17" />
      </button>
    </div>
    <div class="adm-asset-line actions">
      <button class="btn" type="button" :disabled="busy" @click="fileInput?.click()"><Upload :size="15" />{{ busy ? '上传中…' : '上传图片' }}</button>
      <input ref="fileInput" hidden type="file" accept="image/png,image/jpeg,image/webp,image/gif" @change="upload" />
      <label v-if="background" class="fit-control">显示方式
        <select :aria-label="label+'显示方式'" v-model="selection" :disabled="busy">
          <option v-if="inherit" value="">跟随站点</option>
          <option v-for="(name,id) in backgroundModes" :key="id" :value="id">{{name}}</option>
        </select>
      </label>
      <button v-else type="button" class="btn" :disabled="busy" :aria-expanded="opened" @click="opened = !opened">
        内置图标 <ChevronDown :size="14" />
      </button>
    </div>
    <Teleport v-if="background" to="body">
      <dialog ref="preview" class="wall-preview" :aria-label="label+'预览'" @close="previewing=false">
        <template v-if="previewing">
          <Landscape v-bind="picture"/>
          <div class="preview-controls">
            <select v-model="selection" aria-label="预览显示方式">
              <option v-if="inherit" value="">跟随站点</option>
              <option v-for="(name,id) in backgroundModes" :key="id" :value="id">{{name}}</option>
            </select>
            <button type="button" class="btn primary" @click="preview?.close()">完成预览</button>
          </div>
        </template>
      </dialog>
    </Teleport>
    <div v-if="!background && opened" class="adm-symbols">
      <input v-model="query" aria-label="搜索内置图标" placeholder="搜索图标名" type="search" @keydown.enter.prevent />
      <div>
        <button v-for="icon in symbols" :key="icon" class="icon-btn" type="button" :title="icon" :aria-label="icon"
                :aria-pressed="icon === value" @click="value = icon; opened = false; query = ''; error = ''">
          <AppIcon :icon="icon" :size="33" />
        </button>
      </div>
      <small v-if="!symbols.length">没有匹配的图标</small>
    </div>
    <small v-if="error" role="alert">{{ error }}</small>
  </div>
</template>

<style scoped>
.adm-asset { display: grid; gap: 9px; min-width: 0; font-size: 13px; font-weight: 550 }
.adm-asset-line { display: flex; align-items: center; gap: 9px; min-width: 0 }
.adm-asset-line .btn { font-size: 13px; min-height: 34px; padding: 7px 11px }
.adm-asset-line input[hidden] { display: none }
.adm-asset-line input:not([type=file]) { flex: 1; min-width: 0 }
.adm-asset-preview { position:relative; border-radius: 9px; height: 46px; width: 72px; overflow: hidden; background: var(--bg); color: var(--muted); display: grid; place-items: center; flex: none }
.adm-asset-preview img { width: 100%; height: 46px; object-fit: cover }
.expand { position:absolute; right:3px; bottom:3px; background:#08172eb8; color:white; padding:3px; border-radius:4px }
.actions { flex-wrap:wrap }
.actions .fit-control { display:flex; align-items:center; gap:8px; margin-left:auto; font-size:13px; color:var(--muted); white-space:nowrap }
.actions .fit-control select,.preview-controls select { border:1px solid var(--line); background:var(--bg); color:var(--text); border-radius:10px; padding:6px 9px; font-size:14px; min-height:36px; width:auto }
.wall-preview { width:100%; height:100%; max-width:none; max-height:none; border:0; margin:0; padding:0; background:var(--bg); isolation:isolate }
.wall-preview[open] { display:flex; align-items:flex-end; justify-content:center }
.preview-controls { display:flex; align-items:center; gap:10px; margin:0 10px max(22px,env(safe-area-inset-bottom)); padding:9px; background:var(--panel-solid); border:1px solid var(--line); border-radius:16px; box-shadow:var(--shadow) }
.preview-controls select { min-height:41px }
@media (max-width:390px) {
  .actions .fit-control { gap:4px; font-size:12px }
  .actions .btn { padding:7px 9px; gap:4px }
  .actions .fit-control select { padding-inline:5px; font-size:13px }
}
.adm-symbols { display: grid; gap: 8px; padding: 10px; border: 1px solid var(--line); border-radius: 12px }
.adm-symbols > div { display: grid; grid-template-columns: repeat(auto-fill, minmax(43px, 1fr)); gap: 4px; max-height: 220px; overflow: auto }
.adm-symbols .icon-btn { width: 100%; min-height: 44px }
.adm-symbols .icon-btn[aria-pressed=true] { background: var(--accent-soft); border: 1px solid var(--accent) }
.adm-asset small[role=alert] { color: var(--danger) }
</style>
