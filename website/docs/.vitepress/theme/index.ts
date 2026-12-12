import DefaultTheme from 'vitepress/theme'
import type { Theme } from 'vitepress'
import VideoShowcase from './VideoShowcase.vue'
import './custom.css'

export default {
  extends: DefaultTheme,
  enhanceApp({ app }) {
    app.component('VideoShowcase', VideoShowcase)
  },
} satisfies Theme
