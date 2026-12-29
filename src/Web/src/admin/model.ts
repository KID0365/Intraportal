import { api } from '../api'
import type { AppCategory, Site as PublicSite } from '../types'

export type Policy = { captcha: boolean | null; minLength: number | null; strength: number | null }
export type Rule = {
  target: 'app' | 'category'
  targetId: string
  visible: boolean | null
  access: boolean | null
}
export type Member = Policy & {
  id: string
  username: string
  email: string | null
  enabled: boolean
  isAdmin: boolean
  expiresOn: string | null
  groupIds: string[]
  rules: Rule[]
  effective: { captcha: boolean; minLength: number; strength: number }
}
export type UserGroup = Policy & { id: string; name: string; description: string; rules: Rule[] }
export type Category = AppCategory & { guest: boolean; visible: boolean }
export type Entry = {
  id: string
  name: string
  remark: string
  icon: string
  order: number
  guest: boolean | null
  visible: boolean | null
  categoryId: string
  categoryIds: string[]
  url: string
  mode: 'link' | 'proxy' | 'oidc'
  upstreamUrl: string
  header: string
}
export type Site = Required<PublicSite>
export interface AdminState {
  site: Site
  apps: Entry[]
  categories: Category[]
  users: Member[]
  groups: UserGroup[]
}
export type Preview = {
  appId: string
  visible: boolean
  visibleCategoryIds?: string[]
  access: boolean
  visibleSource: string
  accessSource: string
}
export const modes = { link: '普通链接', oidc: 'OIDC', proxy: '代理认证' }
export const endpoint = (collection: string, id = '') =>
  '/api/admin/' + collection + (id ? '/' + encodeURIComponent(id) : '')

export function saveRecord(collection: string, id: string, record: unknown) {
  return api(endpoint(collection, id), { method: id ? 'PUT' : 'POST', body: JSON.stringify(record) })
}

export function present(value: string, query: string) {
  return value.toLowerCase().includes(query.trim().toLowerCase())
}

export function categoryNames(data: AdminState, ids: string[]) {
  return data.categories.filter(c => ids.includes(c.id)).map(c => c.name).join('、')
}

export function clone<T>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T
}

export function orderByPosition(a: Entry | Category, b: Entry | Category) {
  return a.order - b.order || a.name.localeCompare(b.name, 'zh-CN')
}
