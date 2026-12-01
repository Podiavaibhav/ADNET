import '@/styles/main.css'

import { createPinia } from 'pinia'
import { createApp } from 'vue'

import App from '@/App.vue'
import router from '@/router'
import gsapHover from '@/directives/gsapHover'

const app = createApp(App)
app.use(createPinia())
app.use(router)
app.directive('gsap-hover', gsapHover)
app.mount('#app')
