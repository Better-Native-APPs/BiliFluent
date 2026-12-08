import { defineConfig, type DefaultTheme } from 'vitepress'

export const zh = defineConfig({
    lang: 'zh-Hans',
    title: 'BiliFluent',
    themeConfig: {
        nav: [
          { text: '下载应用', link: 'https://github.com/Better-Native-APPs/BiliFluent/releases' },
          { text: '播放体验', link: '/player' },
          { text: '常见问题', link: '/faq' },
        ],
    
        sidebar: [
          {
            text: '概览',
            items: [
              { text: '关于项目', link: '/about' },
              { text: '安装应用', link: '/install' },
              { text: '账号登录', link: '/sign-in' },
              { text: '功能模块', link: '/partition' },
              { text: '常见问题', link: '/faq' },
              { text: '隐私与数据安全', link: '/privacy' }
            ]
          },
          {
            text: '播放',
            items: [
              { text: '播放体验', link: '/player' },
              { text: '播放器自定义', link: '/player-custom' },
              { text: '弹幕体验', link: '/danmaku' },
            ]
          },
        ],

        editLink: {
            pattern: 'https://github.com/Better-Native-APPs/BiliFluent/edit/dev/docs/:path',
            text: '在 GitHub 上编辑此页面'
          },
      
          footer: {
            message: 'BiliFluent 基于 Richasy「哔哩助理」二次开发，遵循 GPL-3.0 协议',
            copyright: `BiliFluent 贡献者；上游 © 2024-${new Date().getFullYear()} 云之幻（Richasy）`
          },
      
          docFooter: {
            prev: '上一页',
            next: '下一页'
          },
      
          outline: {
            label: '页面导航'
          },
      
          lastUpdated: {
            text: '最后更新于',
            formatOptions: {
              dateStyle: 'short',
              timeStyle: 'medium'
            }
          },
          langMenuLabel: '多语言',
          returnToTopLabel: '回到顶部',
          sidebarMenuLabel: '菜单',
          darkModeSwitchLabel: '主题',
          lightModeSwitchTitle: '切换到浅色模式',
          darkModeSwitchTitle: '切换到深色模式'
      }
})
