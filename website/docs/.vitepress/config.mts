import { defineConfig } from 'vitepress'

const guidePages = [
  ['install', '安装与自动更新', 'Install & Auto-Update'],
  ['features', '功能导览', 'Features'],
  ['playback-and-danmaku', '播放与高刷弹幕', 'Playback & High-Hz Danmaku'],
  ['interactive-video', '纯原生互动视频', 'Interactive Video'],
  ['sponsorblock', '空降助手', 'SponsorBlock'],
  ['privacy-and-logging', '隐私、缓存与日志', 'Privacy, Cache & Logging'],
  ['development', '架构与本地构建', 'Architecture & Build']
] as const

const chineseGuide = guidePages.map(([slug, text]) => ({ text, link: `/guide/${slug}` }))
const englishGuide = guidePages.map(([slug, , text]) => ({ text, link: `/en/guide/${slug}` }))

export default defineConfig({
  base: '/BiliFluent/',
  cleanUrls: true,
  lastUpdated: true,
  head: [['link', { rel: 'icon', type: 'image/png', href: '/BiliFluent/favicon.png' }]],
  themeConfig: {
    logo: '/logo.png',
    search: { provider: 'local' },
    socialLinks: [{ icon: 'github', link: 'https://github.com/Better-Native-APPs/BiliFluent' }]
  },
  locales: {
    root: {
      label: '简体中文',
      lang: 'zh-CN',
      title: 'BiliFluent',
      description: '原生 Windows 11 · WinUI 3 + libmpv 哔哩哔哩客户端',
      themeConfig: {
        nav: [
          { text: '首页', link: '/' },
          { text: '指南', items: chineseGuide }
        ],
        sidebar: {
          '/guide/': [{ text: '指南', items: chineseGuide }]
        },
        footer: { message: '基于 MIT 许可证开源。' }
      }
    },
    en: {
      label: 'English',
      lang: 'en-US',
      link: '/en/',
      title: 'BiliFluent',
      description: 'Native Windows 11 WinUI 3 + libmpv Bilibili client',
      themeConfig: {
        nav: [
          { text: 'Home', link: '/en/' },
          { text: 'Guide', items: englishGuide }
        ],
        sidebar: {
          '/en/guide/': [{ text: 'Guide', items: englishGuide }]
        },
        footer: { message: 'Open source under the MIT License.' }
      }
    }
  }
})
