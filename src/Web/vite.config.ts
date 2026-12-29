import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
export default defineConfig({
  base: './',
  plugins: [vue()],
  server: {
    proxy: Object.fromEntries(['/api', '/uploads', '/.well-known', '/connect', '/proxy'].map(path => [path, 'http://127.0.0.1:5080']))
  }
})
