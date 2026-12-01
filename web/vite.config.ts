import { fileURLToPath, URL } from 'node:url'
import tailwindcss from '@tailwindcss/vite'
import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vite'

export default defineConfig({
  plugins: [vue(), tailwindcss()],
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },
  define: {
    'import.meta.env.VITE_DEMO_MODE': JSON.stringify(process.env.VITE_DEMO_MODE === 'true'),
  },
  server: {
    host: '127.0.0.1',
    port: 5173,
    proxy: {
      '/api': 'http://127.0.0.1:8080',
      '/health': 'http://127.0.0.1:8080',
    },
  },
  build: {
    rollupOptions: {
      output: {
        manualChunks(id) {
          // Keep the entire ECharts / ZRender tree in its own chunk so it is
          // never loaded on the login page and so the small MetricCard chunk
          // stays small. It is only loaded when a view that renders an EChart
          // is visited (dashboard / attribution).
          if (id.includes('node_modules/echarts/')) return 'charts-vendor';

          // Put Vue + Pinia + Vue Router in one "app" runtime chunk so the
          // login page does not pay for duplicated runtime code (the previous
          // build duplicated the Vue renderer + Pinia across the app and data
          // chunks). The entry chunk (App, router, stores, lib/api, types)
          // imports from here.
          if (id.includes('node_modules/vue/')) return 'app';
          if (id.includes('node_modules/pinia/')) return 'app';
          if (id.includes('node_modules/vue-router/')) return 'app';
        },
      },
    },
  },
})
