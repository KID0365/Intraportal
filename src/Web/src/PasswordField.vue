<script setup lang="ts">
import { ref, useId, watch } from 'vue'
import { Eye, EyeOff, LockKeyhole } from 'lucide-vue-next'

defineOptions({ inheritAttrs: false })
defineProps<{ label: string; note?: string; hint?: string; lock?: boolean }>()
const value = defineModel<string>({ required: true })
const id = useId()
const revealed = ref(false)

watch(value, text => { if (!text) revealed.value = false })
function maskOnLeave(event: FocusEvent) {
  const field = event.currentTarget as HTMLElement
  if (!field.contains(event.relatedTarget as Node | null)) revealed.value = false
}
function toggle(event: MouseEvent) {
  const button = event.currentTarget as HTMLButtonElement
  // Keep the caret in the input when typing, or focus the button when activated from outside.
  if (!button.parentElement?.contains(document.activeElement)) button.focus({ preventScroll: true })
  revealed.value = !revealed.value
}
</script>

<template>
  <div class="password-group">
    <label class="adm-field" :for="id">{{ label }}{{ note }}</label>
    <span class="password-field" :class="{ lock }" @focusout="maskOnLeave">
      <LockKeyhole v-if="lock" :size="17" aria-hidden="true" />
      <input v-bind="$attrs" :id="id" v-model="value" :type="revealed ? 'text' : 'password'"
             maxlength="256" autocapitalize="off" autocorrect="off" spellcheck="false"
             :aria-describedby="hint ? id + '-hint' : undefined" @keydown.enter="revealed = false" />
      <button v-if="value" type="button" class="icon-btn" :aria-controls="id"
              :aria-label="(revealed ? '隐藏' : '显示') + label"
              :title="revealed ? '隐藏密码' : '显示密码'" @pointerdown.prevent @click="toggle">
        <EyeOff v-if="revealed" :size="18" aria-hidden="true" />
        <Eye v-else :size="18" aria-hidden="true" />
      </button>
    </span>
    <small v-if="hint" :id="id + '-hint'">{{ hint }}</small>
  </div>
</template>

<style scoped>
.password-group { display:grid; gap:7px; align-content:start; min-width:0 }
.password-field { position:relative; display:block; min-width:0 }
.password-field > svg { position:absolute; left:14px; top:50%; transform:translateY(-50%); color:var(--muted); pointer-events:none }
.password-field.lock input { padding-left:43px; min-height:48px }
.password-group .password-field input { padding-right:46px }
/* Edge's built-in reveal control would sit beside the portal's button. */
.password-field input::-ms-reveal { display:none }
.password-field .icon-btn { position:absolute; right:3px; top:50%; transform:translateY(-50%); width:40px; height:40px; min-height:0 }
.password-field .icon-btn:focus-visible { outline:2px solid var(--accent); outline-offset:-3px }
</style>
