<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { FilePenLine, KeyRound, Trash2, TriangleAlert, X } from 'lucide-vue-next'
import type { Confirmation } from './confirmation'

defineProps<{ question: Confirmation }>()
const emit = defineEmits<{ answer: [accepted: boolean] }>()
const icons = { change: TriangleAlert, credential: KeyRound, delete: Trash2, discard: FilePenLine }
const dialog = ref<HTMLDialogElement>()
onMounted(() => dialog.value?.showModal())
onBeforeUnmount(() => dialog.value?.close())
</script>

<template>
  <Teleport to="body">
    <dialog ref="dialog" role="alertdialog" aria-modal="true" class="sheet confirm-dialog" :data-kind="question.kind"
            aria-labelledby="confirm-title" aria-describedby="confirm-description"
            @mousedown.self.prevent @cancel.prevent="emit('answer',false)">
      <header>
        <span class="symbol"><component :is="icons[question.kind]" :size="20" aria-hidden="true" /></span>
        <h2 id="confirm-title">{{ question.title }}</h2>
        <button class="icon-btn" type="button" aria-label="关闭" @click="emit('answer',false)"><X :size="18"/></button>
      </header>
      <div id="confirm-description">
        <p v-if="question.subject" class="subject">
          <strong>{{ question.subject }}</strong>
          <span v-if="question.detail">{{ question.detail }}</span>
        </p>
        <p>{{ question.message }}</p>
      </div>
      <footer>
        <button type="button" class="btn" autofocus @click="emit('answer',false)">{{ question.kind==='discard'?'继续编辑':'取消' }}</button>
        <button type="button" class="btn primary" @click="emit('answer',true)">{{ question.action }}</button>
      </footer>
    </dialog>
  </Teleport>
</template>

<style scoped>
.confirm-dialog { width:min(440px,100% - 28px); border-radius:20px; box-shadow:0 22px 75px #06142b47; overflow-wrap:anywhere }
.confirm-dialog[open] { display:flex; flex-direction:column }
header,footer,.symbol,.subject { display:flex; align-items:center }
header,footer { gap:10px; padding:16px 22px; flex:none }
header { border-bottom:1px solid var(--line) }
h2 { font-size:18px; font-weight:650; flex:1 }
.symbol { width:36px; height:36px; flex:none; justify-content:center; border-radius:11px; color:var(--accent-text); background:var(--accent-soft) }
header .icon-btn { margin-right:-8px }
#confirm-description { overflow:auto; overscroll-behavior:contain; padding:20px 22px 22px; font-size:14px; line-height:1.75; color:var(--muted) }
.subject { gap:3px 10px; flex-wrap:wrap; margin-bottom:7px }
.subject strong { font-size:16px; color:var(--text); font-weight:650 }
.subject span { font-size:13px; padding:1px 8px; border-radius:7px; background:var(--accent-soft) }
footer { justify-content:flex-end; border-top:1px solid var(--line) }
footer .btn { min-width:70px }
footer .btn:focus-visible { outline-width:2px; outline-offset:2px }
[data-kind=delete] .symbol,[data-kind=discard] .symbol { background:color-mix(in srgb,var(--danger) 14%,transparent); color:var(--danger) }
:is([data-kind=delete],[data-kind=discard]) .btn.primary { background:var(--danger); color:var(--bg) }
@media(max-width:480px) {
  header,footer { padding:13px 16px }
  #confirm-description { padding:16px }
  h2 { font-size:17px }
  footer .btn { flex:1; padding:9px 6px }
}
@media(max-height:360px) { .confirm-dialog { max-height:calc(100dvh - 16px) } header,footer { padding-block:8px } }
@media(prefers-reduced-motion:reduce) { .confirm-dialog[open] { animation:none } }
</style>
