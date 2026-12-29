<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { X } from 'lucide-vue-next'
import { discardChanges, useConfirm } from './confirmation'

const props = defineProps<{ title: string; busy?: boolean; dirty?: boolean; error?: string; wide?: boolean }>()
const emit = defineEmits<{ close: []; submit: [] }>()
const dialog = ref<HTMLDialogElement>()
const ask = useConfirm()
async function cancel() {
  if (props.busy) return
  if (!props.dirty || await ask(discardChanges(props.title))) emit('close')
}
onMounted(() => dialog.value?.showModal())
onBeforeUnmount(() => dialog.value?.close())
</script>

<template>
  <dialog ref="dialog" class="adm-sheet" :class="{ wide }" :aria-label="title" @cancel.prevent="cancel">
    <form @submit.prevent="!busy && emit('submit')">
      <header>
        <h3>{{ title }}</h3>
        <button class="icon-btn" type="button" :disabled="busy" aria-label="关闭" @click="cancel"><X :size="18" /></button>
      </header>
      <div class="adm-scroll"><slot /></div>
      <p v-if="error" class="adm-sheet-error" role="alert">{{ error }}</p>
      <footer>
        <slot name="actions">
          <button class="btn" type="button" :disabled="busy" @click="cancel">取消</button>
          <button class="btn primary" type="submit" :disabled="busy">{{ busy ? '保存中…' : '保存' }}</button>
        </slot>
      </footer>
    </form>
  </dialog>
</template>

<style scoped>
.adm-sheet {
  background: var(--panel-solid);
  color: var(--text);
  border: 1px solid var(--line);
  box-shadow: var(--shadow);
  border-radius: 20px;
  padding: 0;
  width: min(600px, calc(100% - 24px));
  margin: auto;
  max-width: none;
  max-height: none;
  overflow: hidden;
}
.adm-sheet::backdrop { background: rgba(6, 20, 33, .5); backdrop-filter: blur(5px) }
.adm-sheet > form { display: flex; flex-direction: column; max-height: min(900px, 92dvh); margin: 0 }
.adm-sheet header, .adm-sheet footer { display: flex; align-items: center; padding: 16px 22px; gap: 10px; flex: none }
.adm-sheet header { justify-content: space-between; border-bottom: 1px solid var(--line) }
.adm-sheet h3 { font-size: 18px; font-weight: 650; margin: 0; color: var(--text); overflow-wrap: anywhere }
.adm-sheet footer { justify-content: flex-end; border-top: 1px solid var(--line); flex-wrap: wrap }
.adm-scroll { overflow-y: auto; padding: 22px; overscroll-behavior: contain; min-height: 0 }
.adm-sheet-error { color: var(--danger); padding: 10px 22px; margin: 0; overflow-wrap: anywhere; max-height: 12vh; overflow-y: auto }
@media(min-width: 760px) {
  .adm-sheet.wide { width: 80vw }
}
@media(min-width: 980px) and (max-height: 820px) {
  .wide :is(header, footer) { padding-block: 12px }
  .wide .adm-scroll { padding-block: 16px }
}
@media(max-width: 600px) {
  .adm-sheet header, .adm-sheet footer, .adm-scroll { padding: 14px }
  .adm-sheet > form { max-height: 95dvh }
}
</style>
