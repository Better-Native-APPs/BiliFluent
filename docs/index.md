---
# https://vitepress.dev/reference/default-theme-home-page
layout: home

hero:
  name: BiliFluent
  text: 为 Windows 优化的哔哩哔哩第三方桌面客户端
  tagline: Fluent UI 原生体验 · 无广告 · 专注低资源占用与流畅播放
  actions:
    - theme: brand
      text: 快速安装
      link: /install
    - theme: alt
      text: 播放体验
      link: /player
    - theme: alt
      text: 关于项目
      link: /about
    - theme: alt
      text: GitHub
      link: https://github.com/Better-Native-APPs/BiliFluent
  image:
    src: /logo-small.svg
    alt: BiliFluent

features:
  - icon: 🚀
    title: Windows 原生体验
    details: 采用 WinUI 3 原生控件与 Mica 材质，支持原生自动更新（App Installer）、bilibili:// 协议接管与系统后台动态通知。
  - icon: 🍃
    title: 省电与硬件自适应
    details: 默认 mpv 内嵌省电弹幕，按显存自动切换「自动」渲染预设，窗口最小化空闲时调度 Windows 效率模式。
  - icon: 📺
    title: 统一播放与自适应画质
    details: 视频与直播共用内置 mpv 内核，支持清晰度/音质无感切换、后台自动换节点、直播 HDR、互动弹幕与章节。
  - icon: 🛡️
    title: 无广告与独立共存
    details: 开源无广告，DPAPI 加密凭据，独立包身份可与官方客户端共存，内置多节点社区空降助手与失效收藏还原。
---

BiliFluent 基于 Richasy 的「哔哩助理」([Bili Copilot](https://github.com/Richasy/Bili.Copilot)) 二次开发，遵循 GPL-3.0 许可协议。

<style>
:root {
  --vp-home-hero-name-color: transparent;
  --vp-home-hero-name-background: -webkit-linear-gradient(-12deg, #DFC3FC 20%, #FD99D0 60%, #FE508E);

  --vp-home-hero-image-background-image: linear-gradient(160deg, #F3F3F3 50%, #FF79B2 60%, #FEB5FE 80%);
  --vp-home-hero-image-filter: blur(44px);
}

@media (min-width: 640px) {
  :root {
    --vp-home-hero-image-filter: blur(56px);
  }
}

@media (min-width: 960px) {
  :root {
    --vp-home-hero-image-filter: blur(68px);
  }
}
</style>
