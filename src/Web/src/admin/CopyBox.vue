<script setup lang="ts">
import { computed, ref } from 'vue'
import { Check, Copy } from 'lucide-vue-next'

const props = defineProps<{ label: string; value: string; multiline?: boolean }>()
const input = ref<HTMLInputElement | HTMLTextAreaElement>()
const result = ref<'ok' | 'manual'>()
const copied = ref('')
const state = computed(() => props.value === copied.value && result.value)
async function copy() {
  const value = props.value
  let ok = false
  try {
    await navigator.clipboard.writeText(value)
    ok = true
  } catch {
    input.value?.focus()
    input.value?.select()
    // 在家庭内网的 HTTP 页面，浏览器可能不提供 Clipboard API。
    try { ok = document.execCommand('copy') } catch { /* 手动复制仍然可用 */ }
  }
  copied.value = value
  result.value = ok ? 'ok' : 'manual'
}
</script>

<template>
  <div class="adm-copy">
    <div>
      <b>{{ label }}</b>
      <button class="btn" type="button" :disabled="!value" :aria-label="'复制' + label" @click="copy">
        <Check v-if="state === 'ok'" :size="15" /><Copy v-else :size="15" />
        {{ state === 'ok' ? '已复制' : '复制' }}
      </button>
    </div>
    <textarea v-if="multiline" ref="input" :aria-label="label" :value="value" spellcheck="false" readonly rows="12" wrap="off" />
    <input v-else ref="input" :value="value" :aria-label="label" readonly spellcheck="false" />
    <small v-if="state === 'manual'" role="status">内容已选中，请手动复制。</small>
  </div>
</template>

<style scoped>
.adm-copy { display: grid; gap: 6px; min-width: 0 }
.adm-copy > div { display: flex; justify-content: space-between; gap: 10px; align-items: center }
.adm-copy b { font-size: 13px; font-weight: 600; overflow-wrap: anywhere }
.adm-copy .btn { min-height: 32px; padding: 6px 10px; font-size: 12px; flex: none }
.adm-copy textarea,.adm-copy input {
  display: block; font: 13px/1.7 Consolas, monospace; width: 100%;
  border-radius: 10px; padding: 10px 12px; color: var(--text); background: var(--bg);
  border: 1px solid var(--line); resize: vertical; min-width: 0;
}
.adm-copy small { color: var(--muted); font-size: 12px }
</style>
