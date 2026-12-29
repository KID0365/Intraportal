/**
 * Build the portal and the SPA, then run from the repository root with
 * Playwright on NODE_PATH and dotnet on PATH:
 *   node tests/browser.cjs path/to/Portal.dll src/Web/dist [/portal]
 * Set CHROME_PATH for a system browser, or install Playwright Chromium.
 * Set PORTAL_SCREENSHOTS=1 to save the two sample ordering dialogs in .work.
 * Only talks to a new, temporary portal instance on the loopback interface.
 */
const assert = require('node:assert/strict')
const { spawn } = require('node:child_process')
const { once } = require('node:events')
const { access, mkdir, mkdtemp, readFile, rm, writeFile } = require('node:fs/promises')
const { join, resolve } = require('node:path')
const { randomUUID } = require('node:crypto')
const { setTimeout: delay } = require('node:timers/promises')
const { chromium, devices } = require('playwright')

const dll = resolve(process.argv[2] || 'src/Portal/bin/Debug/net10.0/Portal.dll')
const web = resolve(process.argv[3] || 'src/Web/dist')
const mount = (process.argv[4] || '').replace(/\/+$/, '')
const desktop = { width: 1366, height: 900 }
const phone = { width: 360, height: 780 }
const button = (scope, name) => scope.getByRole('button', { name, exact: true })
const adminRow = (page, name) => page.locator('.adm-row').filter({ has: page.getByRole('heading', { name, exact: true }) })
const category = (page, name) => page.getByRole('tab', { name, exact: true })
const titles = page => page.locator('.entry strong').allTextContents()
const media = '影音与生活'
const filesGroup = '文件与协作'
const mediaDefault = ['家庭简讯', 'Jellyfin', '家庭相册', '音乐库', '电子书', '网络电台']
const memberDefault = mediaDefault.filter(title => title !== '音乐库')
const filesDefault = ['文件管理', '共享空间', '家庭笔记', '家庭简讯']

// Exercise the pointer handlers through the browser, including touch capture on a phone.
async function dragApp(page, from, to, touch = false) {
  const handle = name => page.locator('dialog[open]').getByLabel('拖动 ' + name, { exact: true })
  const source = handle(from)
  const target = handle(to)
  await source.scrollIntoViewIfNeeded()
  await target.scrollIntoViewIfNeeded()
  const [a, b] = await Promise.all([source.boundingBox(), target.boundingBox()])
  const x = a.x + a.width / 2
  const start = a.y + a.height / 2
  const end = b.y + b.height / 2
  if (!touch) {
    await page.mouse.move(x, start)
    await page.mouse.down()
    await page.mouse.move(x, end, { steps: 10 })
    await page.mouse.up()
    return
  }
  const session = await page.context().newCDPSession(page)
  const send = (type, y) => session.send('Input.dispatchTouchEvent', { type, touchPoints: y == null ? [] : [{ x, y }] })
  try {
    await send('touchStart', start)
    for (let i = 1; i <= 6; i++) await send('touchMove', start + (end - start) * i / 6)
    await send('touchEnd')
  } finally {
    await session.detach()
  }
}

async function savePreferences(page) {
  const dialog = page.locator('dialog[open]')
  await Promise.all([page.waitForResponse('**/api/state'), button(dialog, '保存').click()])
  await dialog.waitFor({ state: 'hidden' })
}

const wallpaperMode = (scope, label) => scope.getByLabel(label + '显示方式', { exact: true })
async function wallpaper(page, url, mode, scope = page.locator('.portal')) {
  const image = scope.locator('.landscape[data-mode="' + mode + '"] img.loaded[src="' + mount + url + '"]')
  if (mode === 'tile') return image.waitFor({ state: 'attached' })
  const fits = { cover: 'cover', contain: 'contain', center: 'none', stretch: 'fill' }
  assert.equal(await image.evaluate(el => getComputedStyle(el).objectFit), fits[mode])
}

async function uploadWallpaper(page, label) {
  // Three opaque stripes make both a dark overlay and incorrect tiling visible.
  const png = await page.evaluate(() => {
    const canvas = document.createElement('canvas')
    canvas.width = 64
    canvas.height = 32
    const ctx = canvas.getContext('2d')
    for (const [x, color] of [[0, 'lime'], [4, 'red'], [32, 'blue']]) {
      ctx.fillStyle = color
      ctx.fillRect(x, 0, 64, 32)
    }
    return canvas.toDataURL().split(',')[1]
  })
  const field = page.getByLabel(label, { exact: true })
  const asset = page.locator('.adm-asset').filter({ has: field })
  await asset.locator('input[type="file"]').setInputFiles({
    name: 'stripes.png', mimeType: 'image/png', buffer: Buffer.from(png, 'base64')
  })
  await page.waitForFunction(el => el.value.startsWith('/uploads/'), await field.elementHandle())
  const url = await field.inputValue()
  assert.match(url, /^\/uploads\/[a-f0-9]+\.png$/)
  return url
}

async function bottomColors(page) {
  // Sample the rendered background, not the original image behind the UI.
  const clip = { x: 0, y: page.viewportSize().height - 32, width: 80, height: 1 }
  const pixels = await page.screenshot({ clip, scale: 'css' })
  return page.evaluate(async base64 => {
    const image = new Image()
    image.src = 'data:image/png;base64,' + base64
    await image.decode()
    const ctx = document.createElement('canvas').getContext('2d')
    ctx.drawImage(image, 0, 0)
    return [7, 39, 71].map(x => [...ctx.getImageData(x, 0, 1, 1).data].slice(0, 3))
  }, pixels.toString('base64'))
}

async function measureWidth(page) {
  const errors = await page.evaluate(() => {
    const nodes = [document.documentElement, ...document.querySelectorAll(
      '.top, .desktop, .entries, .auth-card, .portal-admin, .adm-page, .adm-content, dialog[open], dialog[open] .adm-scroll, dialog[open] .sheet-body, .order-row'
    )]
    return nodes.filter(el => el.scrollWidth > el.clientWidth + 1)
      .map(el => [el.className || el.tagName, el.scrollWidth, el.clientWidth])
  })
  return errors
}

const eye = field => field.locator('..').getByRole('button')
async function fillPassword(field, password) {
  const toggle = eye(field)
  assert.equal(await field.getAttribute('type'), 'password')
  assert.equal(await toggle.count(), 0)
  await field.fill(password)
  assert.equal(await toggle.count(), 1)
  assert.equal(await toggle.getAttribute('type'), 'button')
  await toggle.click()
  assert.equal(await field.getAttribute('type'), 'text')
  assert.ok(await field.inputValue() === password)
  await toggle.click()
  assert.equal(await field.getAttribute('type'), 'password')
}

async function signIn(page, name, password) {
  await page.getByRole('link', { name: '登录', exact: true }).click()
  await page.getByPlaceholder('请输入用户名').fill(name)
  await fillPassword(page.getByPlaceholder('请输入密码'), password)
  await button(page, '登录').click()
  await button(page, '个人设置').waitFor()
  assert.ok((await button(page, '个人设置').textContent()).includes(name))
  assert.doesNotMatch(await page.locator('.desktop').innerText(), /欢迎回家|我的桌面/)
}

async function checkGrouped(page, mediaOrder, filesOrder) {
  const first = category(page, media)
  const second = category(page, filesGroup)
  await first.click()
  assert.equal(await first.getAttribute('aria-selected'), 'true')
  const [left, right] = await Promise.all([first.boundingBox(), second.boundingBox()])
  assert.ok(right.x > left.x && Math.abs(right.y - left.y) < 5, 'horizontal category cards')
  assert.deepEqual(await titles(page), mediaOrder, media)
  await second.click()
  assert.equal(await second.getAttribute('aria-selected'), 'true')
  assert.deepEqual(await titles(page), filesOrder, filesGroup)
}

async function checkTiles(page, count) {
  const entries = page.locator('.entries.rows')
  await entries.waitFor()
  assert.equal(await page.getByRole('tablist', { name: '应用分组' }).count(), 0)
  const names = await titles(page)
  assert.equal(names.length, count)
  assert.equal(new Set(names).size, count, 'applications shared between groups must only appear once')
  assert.ok(names.includes('家庭简讯') && names.includes('Jellyfin') && names.includes('文件管理'))
}

async function checkWideGrid(page) {
  await page.mouse.move(1, 1)
  const columns = await page.locator('.entry').evaluateAll(cards =>
    cards.filter(card => card.offsetTop === cards[0].offsetTop).length)
  assert.ok(columns > 3, 'desktop grid should fit more than three applications in its first row')
  const card = page.locator('.entry').filter({ has: page.getByText('Jellyfin', { exact: true }) })
  const tooltip = card.getByRole('tooltip')
  await tooltip.waitFor({ state: 'hidden' })
  assert.doesNotMatch(await page.locator('.entries').innerText(), /https?:|example\.com/i)
  await card.getByRole('link').hover()
  await tooltip.waitFor()
  assert.equal(await tooltip.textContent(), 'https://jellyfin.example.com/')
}

async function run(browser, origin, token) {
  const base = origin + mount
  const failures = []
  async function checkWidth(page, label) {
    const errors = await measureWidth(page)
    if (errors.length) failures.push(label + ' overflows at ' + page.viewportSize().width + 'px: ' + JSON.stringify(errors))
  }
  const admin = 'owner'
  const member = 'reader'
  const password = () => 'Local#5' + randomUUID()
  const ownerPass = 'A1' + randomUUID().slice(0, 2)
  const memberPass = password()
  const openPage = async options => {
    const page = await browser.newPage({ viewport: desktop, ...options })
    page.setDefaultTimeout(8000)
    page.on('dialog', async native => {
      failures.push('Unexpected browser dialog: ' + native.type())
      await native.dismiss()
    })
    page.on('pageerror', error => failures.push(error.message))
    page.on('response', response => {
      const path = new URL(response.url()).pathname
      if (response.status() >= 400 && path !== '/favicon.ico') failures.push(path + ' returned ' + response.status())
    })
    await page.goto(base)
    return page
  }
  const page = await openPage()
  const dialog = page.locator('dialog[open]')
  const confirmation = page.getByRole('alertdialog')
  const tab = name => button(page.getByRole('navigation', { name: '管理功能' }), name).click()
  async function saveDialog() {
    await button(dialog, '保存').click()
    await dialog.waitFor({ state: 'hidden' })
  }

  await page.getByPlaceholder('输入一次性凭据').fill(token)
  await page.getByLabel('站点名称').fill('家庭门户测试')
  await page.getByPlaceholder('请输入用户名').fill(admin)
  assert.equal(await page.getByPlaceholder('请输入密码').getAttribute('minlength'), '4')
  await fillPassword(page.getByPlaceholder('请输入密码'), ownerPass)
  await page.locator('summary').click()
  await page.getByLabel(/门户公开地址/).fill(origin)
  await page.getByLabel('反代访问门户的内部地址').fill(origin)
  await page.getByLabel(/添加示例/).check()
  await checkWidth(page, 'setup')
  await button(page, '完成初始化').click()
  await button(page, '管理后台').waitFor()
  await checkWidth(page, 'admin desktop')
  await checkWideGrid(page)
  await page.setViewportSize({width: 1920, height: 1080})
  assert.ok(Math.abs((await page.locator('.desktop').boundingBox()).width - 1920 * .8) < 1)
  await page.setViewportSize(desktop)
  await button(page, '退出登录').click()
  await page.getByRole('link', { name: '登录', exact: true }).waitFor()
  assert.doesNotMatch(await page.locator('.desktop').innerText(), /欢迎来访|公开入口/)
  assert.equal(await page.locator('.entry').count(), 3)
  assert.equal(await page.getByRole('link', { name: /Jellyfin/ }).getAttribute('href'), 'https://jellyfin.example.com/')
  await signIn(page, admin, ownerPass)
  await button(page, '管理后台').click()
  await page.getByLabel('站点名称').waitFor()
  await checkWidth(page, 'site settings')
  await page.getByLabel('站点名称').fill('未保存的名称')
  await button(page, '返回桌面').click()
  await button(confirmation, '继续编辑').click()
  assert.equal(await page.getByLabel('站点名称').inputValue(), '未保存的名称')
  await button(page, '返回桌面').click()
  await button(confirmation, '放弃更改').click()
  await button(page, '管理后台').click()
  assert.equal(await page.getByLabel('站点名称').inputValue(), '家庭门户测试')
  const siteImage = await uploadWallpaper(page, '主页默认背景')
  assert.equal(await wallpaperMode(page, '主页默认背景').inputValue(), 'cover')
  await wallpaperMode(page, '主页默认背景').selectOption('contain')
  await page.getByLabel('登录页默认背景', { exact: true }).fill(siteImage)
  await wallpaperMode(page, '登录页默认背景').selectOption('center')
  await Promise.all([page.waitForResponse('**/api/state'), button(page, '保存设置').click()])

  await tab('用户')
  await button(adminRow(page, admin), '编辑').click()
  for (const name of ['管理员', '启用账号']) {
    const field = dialog.getByRole('checkbox', { name, exact: true })
    assert.ok(await field.isChecked() && await field.isDisabled())
  }
  await button(dialog, '取消').click()
  await tab('用户组')
  await button(adminRow(page, '家庭组'), '编辑').click()
  const minLength = dialog.getByLabel(/密码最少字符数/)
  assert.equal(await minLength.getAttribute('min'), '4')
  await minLength.fill('3')
  assert.ok(await minLength.evaluate(input => input.validity.rangeUnderflow))
  await minLength.fill('12')
  await dialog.getByLabel('文件管理访问').selectOption('false')
  await dialog.getByLabel('音乐库显示').selectOption('false')
  await dialog.getByLabel('共享空间显示').selectOption('false')
  await saveDialog()
  await adminRow(page, '家庭组').getByText(/3 条应用规则/).waitFor()

  await page.setViewportSize(phone)
  await tab('用户')
  for (const [name, group] of [[member, '家庭组'], ['captcha-demo', '儿童组']]) {
    await button(page, '新增用户').click()
    await dialog.getByLabel('用户名', { exact: true }).fill(name)
    await dialog.getByLabel(group, { exact: true }).check()
    if (name === member) {
      await dialog.getByText(/密码至少 12 个字符/).waitFor()
      await fillPassword(dialog.getByLabel('初始密码', { exact: true }), password())
      await dialog.getByLabel('共享空间显示').selectOption('true')
      await dialog.getByLabel('文件管理显示').selectOption('true')
    } else {
      await minLength.fill('4')
      await dialog.getByText(/密码至少 4 个字符/).waitFor()
      await dialog.getByLabel('初始密码', { exact: true }).fill('z3' + randomUUID().slice(0, 2))
    }
    await checkWidth(page, 'user editor')
    await saveDialog()
    await adminRow(page, name).waitFor()
  }
  await button(adminRow(page, member), '编辑').click()
  const reset = dialog.getByLabel('重置密码（留空保留原密码）', { exact: true })
  await reset.fill('x')
  await eye(reset).click()
  await reset.clear()
  await fillPassword(reset, memberPass)
  await button(dialog, '保存').click()
  await button(confirmation, '重置密码').click()
  await dialog.waitFor({ state: 'hidden' })
  await button(adminRow(page, member), '权限').click()
  await adminRow(page, '文件管理').getByText('禁止访问').waitFor()
  await adminRow(page, '共享空间').getByText('显示', { exact: true }).waitFor()
  await adminRow(page, '音乐库').getByText('隐藏', { exact: true }).waitFor()
  await checkWidth(page, 'permission preview')
  await tab('应用')
  await button(adminRow(page, '家庭公告'), '编辑').click()
  const remark = dialog.getByLabel('备注', { exact: true })
  const note = '设备放在书房\n每周三维护'
  assert.equal(await remark.getAttribute('maxlength'), '1000')
  await remark.fill(note)
  await dialog.getByLabel('应用名称', { exact: true }).fill('家庭简讯')
  await page.keyboard.press('Escape')
  await button(confirmation, '放弃更改').waitFor()
  await checkWidth(page, 'nested confirmation')
  await page.keyboard.press('Escape')
  await confirmation.waitFor({ state: 'hidden' })
  assert.equal(await dialog.getByLabel('应用名称', { exact: true }).inputValue(), '家庭简讯')
  const groupBox = name => dialog.getByRole('checkbox', { name, exact: true })
  assert.ok(await groupBox(media).isChecked())
  await groupBox(filesGroup).check()
  await checkWidth(page, 'multi-group application editor')
  await saveDialog()
  await adminRow(page, '家庭简讯').waitFor()
  const searchApp = page.getByLabel('查找应用', { exact: true })
  await searchApp.fill('每周三维护')
  assert.equal(await page.locator('.adm-row').count(), 1)
  await adminRow(page, '家庭简讯').getByText('设备放在书房', { exact: false }).waitFor()
  await searchApp.clear()
  await page.getByLabel('筛选应用分组').selectOption('work')
  await button(adminRow(page, '家庭简讯'), '编辑').click()
  assert.equal(await remark.inputValue(), note)
  assert.ok(await groupBox(media).isChecked() && await groupBox(filesGroup).isChecked())
  await remark.clear()
  await Promise.all([page.waitForResponse('**/api/admin/state'), saveDialog()])
  await adminRow(page, '家庭简讯').getByText('设备放在书房', { exact: false }).waitFor({ state: 'hidden' })
  await checkWidth(page, 'catalog')
  await page.setViewportSize(desktop)
  await button(page, '新增应用').click()
  assert.equal(await remark.inputValue(), '')
  assert.ok(Math.abs((await dialog.boundingBox()).width - desktop.width * .8) < 1)
  const [nameField, urlField] = await Promise.all([
    dialog.getByLabel('应用名称', { exact: true }).boundingBox(), dialog.getByLabel(/入口网址/).boundingBox(),
  ])
  assert.ok(urlField.x > nameField.x + nameField.width, 'wide app editor has two columns')
  await checkWidth(page, 'wide app editor')
  await button(dialog, '取消').click()
  await page.setViewportSize(phone)

  // The same application is first in one category and last in the other.
  await tab('应用分组')
  await button(adminRow(page, media), '应用排序').click()
  await dialog.locator('.order-row').first().waitFor()
  await checkWidth(page, 'category ordering')
  await page.setViewportSize(desktop)
  await dragApp(page, '家庭简讯', 'Jellyfin')
  assert.ok(await button(dialog, '上移 家庭简讯').isDisabled())
  if (process.env.PORTAL_SCREENSHOTS === '1') await dialog.screenshot({ path: '.work/order-admin.png' })
  await saveDialog()
  await button(adminRow(page, filesGroup), '应用排序').click()
  await dragApp(page, '家庭简讯', '家庭笔记')
  assert.ok(await button(dialog, '下移 家庭简讯').isDisabled())
  await saveDialog()
  await page.setViewportSize(phone)
  await tab('反向代理')
  assert.match(await page.getByLabel('Nginx 站点配置', { exact: true }).inputValue(), /auth_request/)
  await checkWidth(page, 'nginx template')
  await tab('OIDC 客户端')
  await button(page, '新增客户端').click()
  await dialog.getByLabel(/回调地址/).fill('https://app.example.test/callback')
  await button(dialog, '保存').click()
  await dialog.getByText('保存客户端凭据').waitFor()
  const secret = dialog.getByLabel('客户端密钥', { exact: true })
  const originalSecret = await secret.inputValue()
  assert.ok(originalSecret.length >= 32)
  await checkWidth(page, 'OIDC registration')
  await button(dialog, '已安全保存').click()
  let rotations = 0
  page.on('request', request => {
    if (request.method() === 'POST' && request.url().endsWith('/rotate')) rotations++
  })
  const rotate = button(page.locator('.adm-row'), '重置密钥')
  await rotate.click()
  const cancel = button(confirmation, '取消')
  await cancel.waitFor()
  assert.ok(await cancel.evaluate(el => el === document.activeElement))
  await checkWidth(page, 'key rotation confirmation')
  await cancel.click()
  assert.equal(rotations, 0)
  await rotate.click()
  await button(confirmation, '重置密钥').click()
  await dialog.getByText('保存客户端凭据').waitFor()
  assert.equal(rotations, 1)
  assert.ok((await secret.inputValue()) !== originalSecret)
  await button(dialog, '已安全保存').click()
  await button(page, '返回桌面').click()
  await page.getByText('家庭简讯', { exact: true }).waitFor()
  await checkWidth(page, 'admin mobile')
  await page.setViewportSize(desktop)
  await page.reload()
  await checkGrouped(page, mediaDefault, filesDefault)
  await category(page, filesGroup).press('ArrowLeft')
  assert.equal(await category(page, media).getAttribute('aria-selected'), 'true')
  await button(page, '平铺').click()
  await checkTiles(page, 9)
  assert.equal((await titles(page)).indexOf('家庭简讯'), 5, 'category defaults must not reorder tiles')
  const search = page.getByRole('searchbox', { name: '查找应用或分组' })
  await search.fill('家庭简讯')
  assert.deepEqual(await titles(page), ['家庭简讯'])
  await search.clear()
  await checkWideGrid(page)
  await checkWidth(page, 'admin tiles')
  await button(page, '分组').click()
  await page.locator('.entries.grid').waitFor()

  // A phone requesting a desktop site has a desktop UA but can still use touch.
  const desktopSite = await openPage({ viewport: { width: 980, height: 780 }, hasTouch: true })
  await signIn(desktopSite, member, memberPass)
  await button(desktopSite, '平铺').click()
  await checkTiles(desktopSite, 8)
  assert.ok(!(await titles(desktopSite)).includes('音乐库'))
  await checkWidth(desktopSite, 'touch desktop site')
  await button(desktopSite, '调整应用顺序').click()
  assert.equal(await desktopSite.getByLabel('排序范围').inputValue(), '')
  const promote = button(desktopSite, '上移 家庭相册')
  await promote.click()
  assert.ok(await promote.isDisabled())
  await savePreferences(desktopSite)

  const mobile = await openPage({ viewport: phone, isMobile: true, hasTouch: true, userAgent: devices['Pixel 5'].userAgent })
  await mobile.getByRole('link', { name: '登录', exact: true }).waitFor()
  await wallpaper(mobile, siteImage, 'contain')
  assert.equal(await button(mobile, '平铺').count(), 0)
  assert.equal(await button(mobile, '调整应用顺序').count(), 0)
  await category(mobile, media).click()
  assert.deepEqual(await titles(mobile), ['家庭简讯', 'Jellyfin', '网络电台'])
  await checkWidth(mobile, 'guest mobile')
  // A browser can reload the current URL or replay the original /login navigation
  // when "Request desktop site" changes the UA. Keep this tab and its cookie jar.
  const authRequests = []
  mobile.on('request', request => {
    const path = new URL(request.url()).pathname.slice(mount.length)
    if (path === '/api/login' || path === '/api/logout') authRequests.push(path)
  })
  await signIn(mobile, member, memberPass)
  const navigation = await mobile.evaluate(() => performance.getEntriesByType('navigation')[0].name)
  assert.equal(new URL(navigation).pathname, mount + '/', 'ordinary login replaces the original login document')
  const session = await mobile.context().newCDPSession(mobile)
  const desktopAgent = await desktopSite.evaluate(() => navigator.userAgent)
  const switchMode = async (pc, replayLogin = false) => {
    const userAgent = pc ? desktopAgent : devices['Pixel 5'].userAgent
    await session.send('Emulation.setUserAgentOverride', { userAgent })
    await mobile.setViewportSize(pc ? { width: 980, height: phone.height } : phone)
    if (replayLogin) await mobile.goto(base + '/login')
    else await mobile.reload()
    assert.equal(await mobile.evaluate(() => navigator.userAgent), userAgent)
  }
  for (const replayLogin of [false, true]) {
    for (const pc of [true, false]) {
      await switchMode(pc, replayLogin)
      const state = await (await mobile.request.get(base + '/api/state')).json()
      assert.equal(state.user?.username, member)
      await button(mobile, '个人设置').waitFor()
      assert.ok((await button(mobile, '个人设置').textContent()).includes(member))
      assert.equal(new URL(mobile.url()).pathname, mount + '/')
      assert.equal(await button(mobile, '平铺').count(), pc ? 1 : 0)
      if (pc) await checkTiles(mobile, 8)
    }
  }
  // A valid session must not bypass an explicit OIDC reauthentication challenge.
  const challenge = base + '/login?returnUrl=' + encodeURIComponent(mount + '/connect/authorize?client_id=jellyfin')
  await mobile.goto(challenge)
  await mobile.getByPlaceholder('请输入密码').waitFor()
  assert.equal(mobile.url(), challenge)
  await mobile.goto(base)
  await button(mobile, '个人设置').waitFor()
  assert.deepEqual(authRequests, ['/api/login'])
  assert.equal(await button(mobile, '管理后台').count(), 0)
  assert.equal(await button(mobile, '平铺').count(), 0)
  await mobile.locator('.entries.grid').waitFor()
  assert.ok(!(await titles(mobile)).includes('音乐库'))
  await checkGrouped(mobile, memberDefault, filesDefault)
  await mobile.getByRole('link', { name: /共享空间/ }).waitFor()
  await checkWidth(mobile, 'member grid')
  await button(mobile, '文件管理，当前账号没有访问权限').click()
  await mobile.getByText('当前账号没有访问权限', { exact: true }).waitFor()
  assert.equal(await mobile.locator('dialog[open] a').count(), 0)
  await button(mobile, '关闭').click()
  await button(mobile, '个人设置').click()
  const preferences = mobile.locator('dialog.personal[open]')
  await button(preferences, '松林').click()
  assert.equal(await button(preferences, '平铺').count(), 0)
  const uploaded = await uploadWallpaper(mobile, '个人主页背景')
  await wallpaperMode(preferences, '个人主页背景').selectOption('contain')
  await button(preferences, '预览个人主页背景').click()
  const preview = mobile.locator('dialog.wall-preview[open]')
  await wallpaper(mobile, uploaded, 'contain', preview)
  await preview.getByLabel('预览显示方式').selectOption('tile')
  await wallpaper(mobile, uploaded, 'tile', preview)
  await button(preview, '完成预览').click()
  assert.ok(await preferences.isVisible())
  assert.equal(await wallpaperMode(preferences, '个人主页背景').inputValue(), 'tile')
  await wallpaper(mobile, uploaded, 'tile')
  await preferences.getByLabel('仅在此浏览器记住登录背景', { exact: true }).fill(uploaded)
  await wallpaperMode(preferences, '仅在此浏览器记住登录背景').selectOption('stretch')
  await checkWidth(mobile, 'personal settings')
  await button(preferences, '图标与排序').click()
  const scope = preferences.getByLabel('排序范围')
  await scope.selectOption('media')
  assert.equal(await button(preferences, '下移 家庭简讯').count(), 1)
  assert.equal(await button(preferences, '下移 音乐库').count(), 0)
  await dragApp(mobile, 'Jellyfin', '家庭简讯', true)
  assert.ok(await button(preferences, '上移 Jellyfin').isDisabled())
  await checkWidth(mobile, 'personal ordering')
  if (process.env.PORTAL_SCREENSHOTS === '1') await preferences.screenshot({ path: '.work/order-user.png' })
  await scope.selectOption('work')
  assert.ok(await button(preferences, '下移 家庭简讯').isDisabled())
  await button(preferences, '上移 家庭简讯').click()
  await savePreferences(mobile)
  await mobile.reload()
  await mobile.locator('html[data-theme="pine"]').waitFor()
  await wallpaper(mobile, uploaded, 'tile')
  const red = [255, 0, 0], blue = [0, 0, 255], green = [0, 255, 0]
  assert.deepEqual(await bottomColors(mobile), [red, blue, red], 'original pixels repeat every 64px')
  const personalMedia = ['Jellyfin', '家庭简讯', '家庭相册', '电子书', '网络电台']
  const personalFiles = ['文件管理', '共享空间', '家庭简讯', '家庭笔记']
  await checkGrouped(mobile, personalMedia, personalFiles)
  await page.reload()
  await checkGrouped(page, mediaDefault, filesDefault)
  // Saving an appearance on the phone must not overwrite the desktop layout.
  await desktopSite.reload()
  await checkTiles(desktopSite, 8)
  assert.equal((await titles(desktopSite))[0], '家庭相册')
  await desktopSite.locator('html[data-theme="pine"]').waitFor()
  await wallpaper(desktopSite, uploaded, 'tile')
  await button(desktopSite, '分组').click()
  await checkGrouped(desktopSite, personalMedia, personalFiles)

  // Restore only the active category and verify it in a different browser session.
  await mobile.reload()
  await category(mobile, filesGroup).click()
  await button(mobile, '调整应用顺序').click()
  assert.equal(await scope.inputValue(), 'work')
  await button(preferences, '恢复分组默认排序').click()
  await savePreferences(mobile)
  await desktopSite.reload()
  await checkGrouped(desktopSite, personalMedia, filesDefault)

  // A group move reorders tabs for everyone without disturbing either kind of app order.
  await button(page, '管理后台').click()
  await tab('应用分组')
  const reorder = (client, order) => client.request.put(base + '/api/admin/category-order', {
    headers: { 'X-Portal': '1' }, data: { order },
  })
  assert.equal((await reorder(mobile, ['work', 'media'])).status(), 403)
  assert.equal((await reorder(page, ['media', 'media'])).status(), 409)
  assert.equal((await reorder(page, ['work'])).status(), 409)
  const groupSearch = page.getByLabel('查找应用分组', {exact:true})
  await groupSearch.fill(media)
  await button(page, '分组排序').click()
  await dragApp(page, filesGroup, media)
  assert.ok(await button(dialog, '上移 ' + filesGroup).isDisabled())
  await Promise.all([page.waitForResponse('**/api/admin/state'), saveDialog()])
  await groupSearch.clear()
  assert.deepEqual(await page.locator('.adm-row h3').allTextContents(), [filesGroup, media])
  await mobile.reload()
  await category(mobile, filesGroup).waitFor()
  assert.deepEqual(await mobile.locator('.group-name').allTextContents(), [filesGroup, media])
  assert.deepEqual(await titles(mobile), filesDefault)
  await category(mobile, media).click()
  assert.deepEqual(await titles(mobile), personalMedia)
  await button(page, '分组排序').click()
  await button(dialog, '上移 ' + media).click()
  await Promise.all([page.waitForResponse('**/api/admin/state'), saveDialog()])

  // Later default changes apply to the restored group, leaving the other override intact.
  for (const group of [media, filesGroup]) {
    await button(adminRow(page, group), '应用排序').click()
    await button(dialog, '恢复按排序值').click()
    await saveDialog()
  }
  await mobile.reload()
  await checkGrouped(mobile, personalMedia, ['家庭简讯', '文件管理', '共享空间', '家庭笔记'])
  await button(desktopSite, '平铺').click()
  await checkTiles(desktopSite, 8)
  assert.equal((await titles(desktopSite))[0], '家庭相册')

  // Each reveal control only affects its own field. Leaving it masks the value again.
  await button(mobile, '个人设置').click()
  await button(preferences, '密码').click()
  const nextPass = password()
  const next = preferences.getByLabel('新密码', { exact: true })
  const repeat = preferences.getByLabel('确认新密码', { exact: true })
  await fillPassword(preferences.getByLabel('当前密码', { exact: true }), memberPass)
  await fillPassword(next, nextPass)
  await fillPassword(repeat, nextPass)
  await eye(next).tap()
  const types = () => preferences.locator('.password-field input').evaluateAll(fields => fields.map(field => field.type))
  assert.deepEqual(await types(), ['password', 'text', 'password'])
  await repeat.focus()
  assert.deepEqual(await types(), ['password', 'password', 'password'])
  await checkWidth(mobile, 'password change')
  await Promise.all([mobile.waitForResponse('**/api/state'), button(preferences, '修改密码').click()])
  await preferences.waitFor({ state: 'hidden' })
  await desktopSite.reload()
  await signIn(desktopSite, member, nextPass)
  await button(mobile, '退出登录').click()
  const guestLogin = mobile.getByRole('link', { name: '登录', exact: true })
  await guestLogin.waitFor()
  for (const pc of [true, false]) {
    await switchMode(pc)
    await guestLogin.waitFor()
    assert.equal(await button(mobile, '个人设置').count(), 0)
  }
  await session.detach()
  assert.deepEqual(authRequests, ['/api/login', '/api/logout'])
  await guestLogin.click()
  await wallpaper(mobile, uploaded, 'stretch')
  assert.deepEqual(await bottomColors(mobile), [green, red, red], 'stretch keeps the left edge')
  await button(mobile, '恢复默认背景').click()
  await wallpaper(mobile, siteImage, 'center')
  // An older browser profile only has the URL, so it keeps the original cover behavior.
  await mobile.evaluate(([prefix,url]) => localStorage.setItem('portal.loginBackground'+prefix, url), [mount,uploaded])
  await mobile.reload()
  await wallpaper(mobile, uploaded, 'cover')
  assert.deepEqual(await bottomColors(mobile), [red, red, red], 'cover crops the horizontal edges')
  assert.equal(await page.locator('img[src="' + mount + uploaded + '"]').count(), 0)
  await mobile.getByPlaceholder('请输入用户名').fill('captcha-demo')
  await mobile.getByAltText('图形验证码').waitFor()
  const captcha = mobile.getByLabel('图形验证码', { exact: true })
  assert.equal(await captcha.getAttribute('inputmode'), 'text')
  await captcha.fill('A7b3Q')
  assert.ok(await captcha.evaluate(input => input.checkValidity()))
  await button(mobile, '更换验证码').click()
  await mobile.waitForFunction(() => document.querySelector('#login-captcha')?.value === '')
  await checkWidth(mobile, 'captcha login')
  assert.deepEqual(failures, [])
}

async function main() {
  await access(dll)
  await access(join(web, 'index.html'))
  await mkdir('.work', { recursive: true })
  const work = await mkdtemp(resolve('.work', 'browser-'))
  const config = join(work, 'config')
  await mkdir(config)
  await writeFile(join(config, 'settings.json'), JSON.stringify({logLevel: 'Information',baseURL:mount}))
  const child = spawn('dotnet', [dll], {
    cwd: work, windowsHide: true,
    env: { ...process.env, ASPNETCORE_URLS: 'http://127.0.0.1:0', PORTAL_WEB: web,
      PORTAL_CONFIG: config, PORTAL_RUNTIME: join(work, 'runtime'), PORTAL_SETUP_TOKEN: '', PORTAL_TRUSTED_PROXIES: '' }
  })
  let browser, log = '', startError
  child.on('error', error => { startError = error })
  for (const stream of [child.stdout, child.stderr]) stream.on('data', data => { log = (log + data).slice(-3000) })
  try {
    let base
    for (let i = 0; i < 200 && !base && !startError && child.exitCode === null; i++) {
      await delay(100)
      base = /Now listening on: (http:\/\/127\.0\.0\.1:\d+)/.exec(log)?.[1]
    }
    if (!base) throw startError || Error('Portal failed to start: ' + log)
    const token = (await readFile(join(config, 'setup-token.txt'), 'utf8')).trim()
    browser = await chromium.launch({ executablePath: process.env.CHROME_PATH, headless: true })
    await run(browser, base, token)
    console.log('PASS browser: four-character password, password reveal/reset/change, roles, access, multi-group catalog, proxy template, OIDC client, group cards, unique tiles, responsive columns, URL tooltips, same-tab mobile/desktop session and logout, reauthentication challenge, mouse/touch category ordering, per-user persistence, single-category reset, independent tiles, uploads, full-color wallpapers, five fit modes and alphanumeric CAPTCHA input')
  } finally {
    if (browser) await browser.close()
    if (child.pid && child.exitCode === null && child.signalCode === null) {
      const done = once(child, 'exit')
      child.kill()
      await done
    }
    await rm(work, { recursive: true, force: true, maxRetries: 3 })
  }
}

main().catch(error => { console.error(error); process.exitCode = 1 })
