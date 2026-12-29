<script setup lang="ts">
import {computed,ref,watch} from 'vue'
import {usableImage, type BackgroundMode} from './types'
import { imageSource } from './paths'
const props=defineProps<{src:string;mode:BackgroundMode}>()
const image=computed(()=>imageSource(props.src))
const loaded=ref(false)
watch(()=>props.src,()=>loaded.value=false)
const dust=Array.from({length:76},(_,i)=>({x:(i*97.22)%1200,y:8+(i*i*1.77)%164,r:i%4===0?1.15:.64}))
</script>
<template>
  <div class="landscape" aria-hidden="true" :data-mode="mode"
       :style="loaded && mode==='tile' ? {backgroundImage:'url('+JSON.stringify(image)+')'} : undefined">
    <div v-if="!loaded" class="horizon">
      <span class="orb"></span>
      <svg viewBox="0 0 1200 490" preserveAspectRatio="none">
        <defs>
          <linearGradient id="fade-mount" x2="0" y2="1"><stop stop-color="var(--air)" stop-opacity="0"/><stop offset="1" stop-color="var(--bg)"/></linearGradient>
          <linearGradient id="lake" x2="0" y2="1"><stop stop-color="var(--air)" stop-opacity=".48"/><stop offset=".8" stop-color="var(--bg)"/></linearGradient>
          <linearGradient id="haze" x2="1" y2="0"><stop stop-color="var(--sky)" stop-opacity=".66"/><stop offset=".65" stop-color="var(--sky)" stop-opacity="0"/></linearGradient>
          <path id="tree" d="M0 0 -3 7 -1 6 -6 13 -3 12 -8 20 -4 19 -9 27 -1 26 -1 32 1 32 1 26 9 27 4 19 8 20 3 12 6 13 1 6 3 7Z"/>
        </defs>
        <circle v-for="p in dust" :key="p.x" :cx="p.x" :cy="p.y" :r="p.r" fill="#ffffffa6"/>
        <path d="M0 126 48 137 117 114 148 129 219 118 290 162 330 142 426 199 502 157 572 185 655 128 672 135 725 116 793 145 835 175 870 159 897 163 988 128 1024 150 1131 106 1200 134V310H0Z" fill="var(--far)"/>
        <path d="M0 187 78 191 213 142 321 177 410 191 486 158 565 210 634 194 680 211 753 188 793 212 861 185 920 202 1010 172 1044 174 1119 150 1200 114V308H0Z" fill="var(--middle)"/>
        <path d="M0 167 92 187 143 179 214 200 266 246 343 193 383 178 454 209 495 243 550 222 610 240 675 216 720 238 769 219 845 238 936 210 1040 181 1084 201 1172 169 1200 171V305H0Z" fill="var(--near)"/>
        <path d="M0 270H1200V480H0Z" fill="url(#lake)"/>
        <g stroke="var(--sun)" opacity=".35" stroke-linecap="round"><path d="M851 272h84m-92 3h71m-22 4h35m-95 3h113m-62 6h71m-121 4h71m-24 3h54m-120 8h93m-88 6h131m-64-12h48m-61 18h80m-153 6h51"/></g>
        <g fill="var(--bg)">
          <path d="M0 195 76 210 185 201 258 226 345 219 434 254 531 250 659 271 762 289 634 297 735 310 535 331 618 378 0 394Z"/>
          <path d="M1200 170 1160 191 1133 208 1091 219 1070 232 1013 238 974 255 932 264 960 275 1092 278 1002 293 928 316 1200 343Z"/>
          <use v-for="i in 31" :key="i" href="#tree" :transform="'translate('+(1200-i*4)+' '+(164+i*2.17-(i%5)*6)+') scale('+(1.3+i%6*.27)+')'"/>
        </g>
        <path fill="url(#haze)" d="M0 0H1200V490H0Z"/>
        <path d="M0 210H1200V490H0Z" fill="url(#fade-mount)"/>
        <g fill="none" stroke="var(--bird)" stroke-linecap="round" opacity=".73" stroke-width="1.8">
          <path d="M733 105q7 0 13 5 2-7 12-10m10-14q5 0 8 4 2-4 7-6m-9 36q4 0 8 3 2-4 7-5"/>
        </g>
      </svg>
    </div>
    <img v-if="usableImage(src)" :key="src" :src="image" referrerpolicy="no-referrer" alt="" :class="{loaded}" @load="loaded=true" @error="loaded=false"/>
  </div>
</template>
<style scoped>
.landscape{position:fixed;inset:0;pointer-events:none;z-index:-1;background:var(--bg);overflow:hidden}
.horizon{height:clamp(480px,66vh,720px);position:relative;overflow:hidden;background:radial-gradient(ellipse 54% 54% at 74% 43%,var(--air),transparent 99%),linear-gradient(var(--sky),var(--bg))}
.horizon:after{content:'';position:absolute;inset:0;background:linear-gradient(transparent 47%,var(--bg) 97%)}
.horizon svg,.landscape img{position:absolute;inset:0;width:100%;height:100%}
.orb{position:absolute;left:74%;top:35%;transform:translate(-50%,-50%);border-radius:50%;width:clamp(90px,8vw,130px);aspect-ratio:1;background:radial-gradient(ellipse at 50% 30%,var(--sun),var(--air));box-shadow:0 0 80px 24px color-mix(in srgb,var(--sun) 34%,transparent)}
.landscape img{object-fit:cover}
.landscape img:not(.loaded),.landscape[data-mode=tile] img{visibility:hidden}
.landscape[data-mode=contain] img{object-fit:contain}
.landscape[data-mode=stretch] img{object-fit:fill}
.landscape[data-mode=center] img{object-fit:none}
.landscape[data-mode=tile]{background-repeat:repeat;background-position:left top}
@media(max-width:720px){.horizon{width:165%;left:-44%;height:440px}.orb{width:75px}}
</style>
