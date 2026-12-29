<script setup lang="ts">
import { ref, computed, watch } from 'vue'
import { colorsFor, symbols } from './icons'
import { usableImage } from './types'
import { imageSource } from './paths'
const props = withDefaults(defineProps<{icon:string;size?:number;plain?:boolean}>(),{size:42})
const failed = ref(false)
const symbol = computed(()=>Object.hasOwn(symbols, props.icon) ? symbols[props.icon] : symbols.globe)
const image = computed(()=>!failed.value && usableImage(props.icon))
watch(()=>props.icon,()=>failed.value=false)
</script>
<template>
  <span class="portal-icon" :class="{raw:plain,picture:image}" :style="{width:size+'px',height:size+'px',background:plain||image?undefined:colorsFor(icon)}" aria-hidden="true">
    <img v-if="image" :src="imageSource(icon)" referrerpolicy="no-referrer" alt="" @error="failed=true" draggable="false"/>
    <svg v-else-if="icon==='jellyfin'" width="66%" height="66%" viewBox="0 0 32 32" fill="none"><path stroke="currentColor" stroke-width="2.5" stroke-linejoin="round" d="M13.5 5Q16 1 18.5 5L29 24Q30 27 26 27H6Q2 27 3 24Z"/><path fill="currentColor" d="M16 12 21 21H11Z"/></svg>
    <component :is="symbol" v-else :size="plain?size:Math.round(size*.59)" :stroke-width="1.8" />
  </span>
</template>
<style scoped>
.portal-icon { flex:none; display:inline-grid; place-items:center; position:relative; border-radius:29%; color:white; box-shadow:inset 0 1px 1px #ffffff55,0 4px 10px #10204e22 }
.portal-icon.raw,.portal-icon.picture{box-shadow:none;color:inherit}
.portal-icon img{width:100%;height:100%;object-fit:contain;border-radius:22%;display:block;position:absolute}
</style>
