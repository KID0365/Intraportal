<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { Search, X, LayoutGrid, GalleryHorizontal, LockKeyhole, MoreHorizontal, ArrowUpRight, ArrowUpDown, Copy, FolderOpen, PencilLine, Ban, Settings2 } from 'lucide-vue-next'
import AppIcon from './AppIcon.vue'
import { loginPath } from './paths'
import { appsInCategory, orderByIds, type PortalState, type PortalApp } from './types'

const props = defineProps<{state:PortalState;layout:'grid'|'rows';mobile:boolean}>()
const emit = defineEmits<{layout:[value:string];edit:[id:string,scope:string];admin:[]}>()
const query=ref('')
const info=ref<PortalApp>()
const copyStatus=ref('')
const dialog=ref<HTMLDialogElement>()
const tabs=ref<HTMLElement>()
const selected=ref('')
const term=computed(()=>query.value.trim().toLowerCase())
const ordered=computed(()=>orderByIds(props.state.apps,props.state.preferences.order))
const grouped=computed(()=>props.state.categories.map(c=>({
  ...c,apps:appsInCategory(props.state.apps,c,props.state.preferences)
})).filter(group=>group.apps.length))
const groups=computed(()=>!term.value?grouped.value:grouped.value.map(group=>
  group.name.toLowerCase().includes(term.value)?group:{
    ...group,apps:group.apps.filter(app=>[app.name,app.url].some(s=>s.toLowerCase().includes(term.value)))
  }
).filter(group=>group.apps.length))
const active=computed(()=>groups.value.find(g=>g.id===selected.value)??groups.value[0])
const scope=computed(()=>props.layout==='grid'?active.value?.id??'':'')
const entries=computed(()=>{
  if(props.layout==='grid')return active.value?.apps??[]
  if(!term.value)return ordered.value
  const matches=new Set(groups.value.flatMap(g=>g.apps))
  return ordered.value.filter(a=>matches.has(a))
})
watch([()=>active.value?.id, tabs],()=>{
  const tab=tabs.value?.querySelector<HTMLElement>('[aria-selected="true"]')
  if(tab)tab.scrollIntoView({block:'nearest',inline:'nearest'})
},{flush:'post'})
function navigate(e:KeyboardEvent,index:number){
  const length=groups.value.length
  const positions:Record<string,number>={ArrowLeft:(index+length-1)%length,ArrowRight:(index+1)%length,Home:0,End:length-1}
  if(!Object.hasOwn(positions,e.key))return
  e.preventDefault()
  const next=positions[e.key]
  selected.value=groups.value[next].id
  tabs.value?.querySelectorAll<HTMLButtonElement>('[role=tab]')[next]?.focus()
}
function describe(a:PortalApp) {
  info.value=a
  copyStatus.value=''
  dialog.value?.showModal()
}
function icon(a:PortalApp) {
  return props.state.preferences.icons[a.id]||a.icon||'globe'
}
function blocked(a:PortalApp){return a.mode!=='link' && !!props.state.user && !a.canAccess}
function address(a:PortalApp) {
  // Let the configured provider decide access, including for users who hide this tile.
  return blocked(a)?undefined:a.url
}
function accessLabel(a:PortalApp){
  return a.mode==='link'?'普通链接':!props.state.user?'登录后验证访问权限':blocked(a)?'当前账号没有访问权限':a.mode==='oidc'?'OIDC 单点登录':'代理认证'
}
async function copyUrl(url:string){
  try{await navigator.clipboard.writeText(url);copyStatus.value='网址已复制'}
  catch{dialog.value?.querySelector('input')?.select();copyStatus.value='已选中网址，请手动复制'}
}
</script>
<template>
  <main class="desktop" aria-label="应用桌面">
    <div class="desk-tools">
      <label class="filter">
        <Search :size="18"/>
        <input v-model="query" type="search" placeholder="查找应用或分组" aria-label="查找应用或分组">
        <button v-if="query" class="icon-btn" aria-label="清除搜索" @click="query=''"><X :size="16"/></button>
      </label>
      <button v-if="state.user && state.apps.length" class="sort-btn" aria-label="调整应用顺序"
        :title="scope?'调整「'+active.name+'」的应用顺序':'调整平铺顺序'" @click="emit('edit','',scope)">
        <ArrowUpDown :size="17"/><span>排序</span>
      </button>
      <div v-if="!mobile" class="layout-switch" role="group" aria-label="布局">
        <button title="按应用分组查看" aria-label="分组" :aria-pressed="layout==='grid'" @click="emit('layout','grid')"><GalleryHorizontal :size="18"/>分组</button>
        <button title="查看全部应用" aria-label="平铺" :aria-pressed="layout==='rows'" @click="emit('layout','rows')"><LayoutGrid :size="18"/>平铺</button>
      </div>
    </div>
    <div v-if="!entries.length" class="no-apps">
      <FolderOpen :size="38" :stroke-width="1.3"/>
      <h2>{{ query?'没有找到匹配的应用':'暂时没有可用的应用' }}</h2>
      <button v-if="query" class="btn" @click="query=''">显示全部</button>
      <a v-else-if="!state.user" :href="loginPath" class="btn">登录门户</a>
      <button v-else-if="state.user.isAdmin" @click="emit('admin')" class="btn"><Settings2 :size="16"/>进入管理后台</button>
      <p v-else>请联系管理员开通访问权限。</p>
    </div>
    <section v-else class="app-group">
      <div v-if="layout==='grid'" ref="tabs" class="group-strip" role="tablist" aria-label="应用分组">
        <button v-for="(group,index) in groups" :id="'group-'+group.id" :key="group.id" class="group-card"
          role="tab" :aria-label="group.name" :title="group.name" aria-controls="desktop-apps"
          :aria-selected="active.id===group.id" :tabindex="active.id===group.id?0:-1"
          @click="selected=group.id" @keydown="navigate($event,index)">
          <AppIcon :icon="group.icon||'folder'" :size="22" plain/>
          <span class="group-name">{{group.name}}</span>
        </button>
      </div>
      <div id="desktop-apps" class="entries" :class="layout"
           :role="layout==='grid'?'tabpanel':'group'" :aria-labelledby="layout==='grid'?'group-'+active.id:undefined"
           :aria-label="layout==='rows'?'全部应用':undefined">
        <article v-for="app in entries" :key="app.id" class="entry" :class="{blocked:blocked(app)}">
          <component :is="blocked(app)?'button':'a'" :href="address(app)" :target="blocked(app)?undefined:'_blank'" rel="noopener noreferrer"
             class="launch" :aria-label="app.name+'，'+accessLabel(app)" :aria-describedby="'tip-'+app.id" @click="blocked(app)&&describe(app)">
            <AppIcon :icon="icon(app)" :size="51"/>
            <span class="app-label"><strong>{{app.name}}</strong></span>
            <span v-if="blocked(app)||(!state.user&&app.mode!=='link')" class="restricted">
              <Ban v-if="blocked(app)" :size="14"/><LockKeyhole v-else :size="14"/>
            </span>
          </component>
          <button class="info-btn" :aria-label="app.name+' 详情'" @click="describe(app)"><MoreHorizontal :size="17"/></button>
          <span :id="'tip-'+app.id" role="tooltip" class="tip">{{app.url}}</span>
        </article>
      </div>
    </section>

    <dialog ref="dialog" aria-label="应用详情" class="sheet" @click.self="dialog?.close()">
      <template v-if="info">
        <div class="sheet-head">
          <AppIcon :icon="icon(info)" :size="42"/><h2 style="flex:1">{{ info.name }}</h2>
          <button class="icon-btn" @click="dialog?.close()" aria-label="关闭"><X :size="19"/></button>
        </div>
        <div class="sheet-body profile-form">
          <p :class="blocked(info)?'error-line':'hint'">{{accessLabel(info)}}</p>
          <label>入口网址
            <span class="url-copy"><input :value="info.url" readonly @focus="($event.target as HTMLInputElement).select()">
            <button class="icon-btn" aria-label="复制网址" @click="copyUrl(info.url)"><Copy :size="17"/></button></span>
          </label>
          <p v-if="copyStatus" role="status" class="hint">{{copyStatus}}</p>
          <div class="sheet-actions">
            <button class="btn" v-if="state.user" @click="dialog?.close();emit('edit',info.id,scope)"><PencilLine :size="16"/>自定义图标</button>
            <a class="btn primary" v-if="!blocked(info)" :href="address(info)" target="_blank" rel="noopener noreferrer" @click="dialog?.close()">打开应用<ArrowUpRight :size="16"/></a>
          </div>
        </div>
      </template>
    </dialog>
  </main>
</template>
<style scoped>
.desktop{padding:clamp(14px,3.4vh,36px) 0 70px;animation:arrive .3s ease}
.desk-tools,.filter,.layout-switch,.no-apps,.url-copy,.group-card,.sort-btn{display:flex;align-items:center}
.desk-tools{justify-content:space-between;gap:13px;margin-bottom:23px}
.filter,.layout-switch,.group-card,.entry,.sort-btn{
  background:var(--panel);border:1px solid var(--line);border-radius:15px;backdrop-filter:blur(22px);
  box-shadow:0 4px 22px #0619440e;transition:background-color .17s,border-color .17s,transform .17s
}
.filter,.layout-switch{padding:4px;color:var(--muted)}
.filter{flex:1;max-width:405px;gap:11px;padding-left:15px;min-height:49px;min-width:0}
.filter:focus-within{border-color:var(--accent)}
.filter input{background:none;border:0;min-width:0;flex:1;height:38px;font-size:14px;color:var(--text)}
.filter input:focus-visible{outline:none}
.filter input::-webkit-search-cancel-button{display:none}
.filter .icon-btn{width:39px;height:39px;min-height:39px}
.sort-btn{margin-left:auto;height:49px;gap:7px;padding:0 15px;font-size:14px;font-weight:550}
.sort-btn:hover{border-color:var(--accent);color:var(--accent-text)}
.layout-switch{gap:2px}
.layout-switch button{display:flex;align-items:center;gap:7px;padding:0 15px;height:39px;font-size:14px;font-weight:550;border-radius:11px;white-space:nowrap}
.layout-switch button:hover{background:var(--accent-soft);color:var(--accent-text)}
.layout-switch button[aria-pressed=true],.group-card[aria-selected=true]{
  color:var(--on-accent);background-color:var(--accent);box-shadow:0 1px 5px #07153a1c
}
.group-strip{
  display:flex;gap:12px;overflow-x:auto;margin-bottom:23px;
  overscroll-behavior-x:contain;scrollbar-width:thin;scrollbar-color:var(--line) transparent
}
.group-card{flex:none;gap:12px;min-height:64px;padding:12px 24px;font-weight:600;max-width:min(315px,90%);text-align:left}
.group-card:focus-visible{outline:2px solid currentColor;outline-offset:-5px}
.group-card:hover{border-color:var(--accent)}
.group-name{text-overflow:ellipsis;white-space:nowrap;overflow:hidden}
.entries{display:grid;gap:clamp(10px,1.1vw,15px);grid-template-columns:repeat(auto-fill,minmax(clamp(120px,13vw,166px),1fr))}
.entry{display:grid;position:relative;min-width:0;border-radius:var(--radius)}
.entry:hover,.entry:focus-within{z-index:2;border-color:color-mix(in srgb,var(--accent) 75%,transparent);background-color:color-mix(in srgb,var(--accent) 11%,var(--panel-solid))}
@media(hover:hover){.entry:has(.launch:hover){transform:translateY(-3px)}}
.launch{min-width:0;border-radius:inherit;display:flex;align-items:center;flex-direction:column;justify-content:center;gap:12px;padding:23px 10px 18px;text-align:center;min-height:131px}
.app-label{min-width:0;max-width:100%}
.app-label strong{font-size:15px;font-weight:550;display:-webkit-box;-webkit-box-orient:vertical;-webkit-line-clamp:2;line-height:1.4;overflow-wrap:anywhere;overflow:hidden}
.info-btn,.restricted{display:grid;place-items:center;position:absolute;color:var(--muted)}
.info-btn{top:3px;right:4px;width:31px;height:31px;border-radius:10px}
.info-btn:hover{background:var(--accent-soft);color:var(--text)}
.restricted{top:12px;left:12px;color:var(--accent-text)}
.blocked .restricted{color:var(--danger)}
.blocked .launch{opacity:.8}
.tip{visibility:hidden;pointer-events:none;opacity:0;position:absolute;left:50%;bottom:calc(100% + 7px);transform:translateX(-50%);background:var(--panel-solid);border:1px solid var(--line);color:var(--text);padding:8px 11px;border-radius:10px;font-size:12px;font-weight:500;overflow-wrap:anywhere;box-shadow:var(--shadow);width:max-content;max-width:100%;max-height:130px;overflow:hidden;transition:opacity .16s}
.launch:focus-visible~.tip{visibility:visible;opacity:1}
@media(hover:hover){.launch:hover~.tip{visibility:visible;opacity:1;transition-delay:.28s}}
.no-apps{flex-direction:column;text-align:center;gap:14px;padding:46px 16px;border-radius:var(--radius);background:var(--panel)}
.no-apps h2{font-size:18px}
.no-apps p{color:var(--muted)}
.url-copy{gap:9px}
@media(max-width:640px){
  .desktop{padding-top:10px}
  .desk-tools{gap:8px;margin-bottom:17px}
  .filter{gap:8px;max-width:none;padding-left:12px}
  .filter input{font-size:16px}
  .filter input::placeholder{font-size:14px}
  .layout-switch button{padding:0 9px}
  .layout-switch svg{display:none}
  .sort-btn{padding:0 12px}
  .sort-btn:has(+.layout-switch) span{display:none}
  .group-strip{gap:9px;margin-bottom:17px}
  .group-card{min-height:53px;gap:9px;padding:8px 17px;font-size:14px}
  .group-card :deep(.portal-icon){transform:scale(.9)}
  .entries{gap:9px;grid-template-columns:repeat(auto-fill,minmax(min(118px,(100% - 18px)/3),1fr))}
  .entry{border-radius:15px}
  .launch{min-height:108px;padding:25px 5px 13px;gap:9px;justify-content:flex-start}
  .launch :deep(.portal-icon){width:41px!important;height:41px!important}
  .launch :deep(.portal-icon svg){max-width:70%}
  .app-label strong{font-size:13px}
  .info-btn{top:0;right:0}
  .restricted{top:8px;left:8px}
}
@media(max-width:390px){
  .filter{gap:5px;padding-left:9px}
  .filter input::placeholder{font-size:13px}
  .group-card{gap:7px;padding:8px 13px}
  .launch :deep(.portal-icon){max-width:36px;max-height:36px}
}
</style>
