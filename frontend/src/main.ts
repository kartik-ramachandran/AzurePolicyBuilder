import { createApp } from 'vue'
import { createPinia } from 'pinia'
import App from './App.vue'
import router from './router'
import './palette.css'
import './style.css'
import './look.css'

const app = createApp(App)

app.use(createPinia())
app.use(router)

app.mount('#app')
