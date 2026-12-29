<script setup lang="ts" generic="T extends {id:string;name:string;icon:string}">
import { onBeforeUnmount, ref } from 'vue'
import { ChevronUp, ChevronDown, GripVertical } from 'lucide-vue-next'
import AppIcon from './AppIcon.vue'

const props=defineProps<{apps:T[]; disabled?:boolean; icons?:Record<string,string>}>()
const emit=defineEmits<{reorder:[ids:string[]]}>()
const list=ref<HTMLElement>()
const announcement=ref('')
const drag=ref<{pointer:number; from:number; to:number; offset:number}>()
let scrollBox:HTMLElement|null=null
let clientY=0
let grabY=0
let frame=0

function move(from:number,to:number){
  if(props.disabled||drag.value||from===to||to<0||to>=props.apps.length)return
  const ids=props.apps.map(app=>app.id)
  ids.splice(to,0,...ids.splice(from,1))
  emit('reorder',ids)
  announcement.value=props.apps[from].name+' 已移至第 '+(to+1)+' 位'
}
function start(event:PointerEvent,index:number){
  if(props.disabled||props.apps.length<2||drag.value||!event.isPrimary||event.button!==0)return
  const row=event.currentTarget as HTMLElement
  const target=event.target as Element
  // The handle reserves touch gestures for sorting, leaving the rest of the row scrollable.
  if(!target.closest('.grip')&&(event.pointerType!=='mouse'||target.closest('button')))return
  event.preventDefault()
  row.querySelector('button')?.focus({preventScroll:true})
  row.setPointerCapture(event.pointerId)
  scrollBox=row.closest('.sheet-body,.adm-scroll')
  clientY=event.clientY
  grabY=clientY-row.getBoundingClientRect().top
  drag.value={pointer:event.pointerId,from:index,to:index,offset:0}
}
function position(){
  const current=drag.value
  if(!current||!list.value)return
  const items=list.value.children
  const source=items[current.from].getBoundingClientRect()
  // Keep the floating row inside the list so it cannot extend the scrollable area.
  const bounds=list.value.getBoundingClientRect()
  current.offset=Math.max(bounds.top,Math.min(clientY-grabY,bounds.bottom-source.height))-source.top
  let target=0
  while(target<items.length-1 && clientY>items[target].getBoundingClientRect().bottom)target++
  current.to=target
}
function autoScroll(){
  frame=0
  if(!drag.value||!scrollBox)return
  const {top,bottom}=scrollBox.getBoundingClientRect()
  const step=clientY<top+34?-8:clientY>bottom-34?8:0
  const previous=scrollBox.scrollTop
  scrollBox.scrollTop+=step
  if(previous!==scrollBox.scrollTop){
    position()
    frame=requestAnimationFrame(autoScroll)
  }
}
function track(event:PointerEvent){
  if(event.pointerId!==drag.value?.pointer)return
  clientY=event.clientY
  position()
  if(!frame)frame=requestAnimationFrame(autoScroll)
}
function cancel(){
  cancelAnimationFrame(frame)
  frame=0
  drag.value=undefined
  scrollBox=null
}
function finish(event:PointerEvent){
  if(event.pointerId!==drag.value?.pointer)return
  track(event)
  const {from,to}=drag.value
  cancel()
  move(from,to)
}
onBeforeUnmount(cancel)
</script>

<template>
  <div ref="list" role="list" @pointermove="track" @pointerup="finish" @pointercancel="cancel" @lostpointercapture="cancel"
       @keydown.esc="drag && ($event.preventDefault(),cancel())">
    <div v-for="(app,i) in apps" :key="app.id" role="listitem" class="order-item"
         :class="{before:drag?.to===i && i<drag.from,after:drag?.to===i && i>drag.from}">
      <div class="order-row" :class="{moving:drag?.from===i}" @pointerdown="start($event,i)"
           :style="drag?.from===i?{transform:'translateY('+drag.offset+'px)'}:undefined"
           @keydown.alt.up.prevent="move(i,i-1)" @keydown.alt.down.prevent="move(i,i+1)">
        <button class="icon-btn grip" type="button" :disabled="disabled||apps.length<2" :aria-label="'拖动 '+app.name"
                aria-keyshortcuts="Alt+ArrowUp Alt+ArrowDown" title="拖动排序，或按 Alt + ↑ / ↓">
          <GripVertical :size="19"/>
        </button>
        <AppIcon :icon="icons?.[app.id]||app.icon" :size="34"/>
        <span class="order-name">{{app.name}}<slot name="subtitle" :app="app"/></span>
        <button class="icon-btn" type="button" :aria-label="'上移 '+app.name" :disabled="disabled||i===0" @click="move(i,i-1)"><ChevronUp :size="18"/></button>
        <button class="icon-btn" type="button" :aria-label="'下移 '+app.name" :disabled="disabled||i===apps.length-1" @click="move(i,i+1)"><ChevronDown :size="18"/></button>
        <slot name="action" :app="app"/>
      </div>
      <slot name="editor" :app="app"/>
    </div>
  </div>
  <span class="order-status" aria-live="polite">{{announcement}}</span>
</template>

<style scoped>
.order-item{position:relative;border-bottom:1px solid var(--line)}
.before::before,.after::after{content:'';position:absolute;height:3px;left:0;right:0;border-radius:3px;background:var(--accent);z-index:2}
.before::before{top:-2px}
.after::after{bottom:-2px}
.order-row{display:flex;align-items:center;gap:5px;padding:6px 0;cursor:grab;font-size:14px;user-select:none;-webkit-user-select:none}
.order-row.moving{position:relative;z-index:1;border-radius:12px;box-shadow:var(--shadow),inset 0 0 0 1px var(--accent);background:var(--panel-solid);opacity:.88}
.order-name{flex:1;overflow-wrap:anywhere;margin-left:4px;min-width:0}
.grip{cursor:grab;touch-action:none;-webkit-touch-callout:none}
.moving,.moving .grip{cursor:grabbing}
.order-status{position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%)}
@media(max-width:440px){
  .order-row{gap:1px}
  .order-row :deep(.icon-btn){width:34px}
}
</style>
