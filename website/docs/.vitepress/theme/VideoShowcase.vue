<script setup lang="ts">
import { ref } from 'vue'
import { withBase } from 'vitepress'

const props = withDefaults(
  defineProps<{
    title?: string
    subtitle?: string
    src?: string
    poster?: string
    fallbackText?: string
    releasesUrl?: string
  }>(),
  {
    title: '产品演示',
    subtitle: '原生 Windows 11 Fluent 体验 · 极致低占用 · 超越原版的独家增强',
    src: 'https://github.com/Better-Native-APPs/BiliFluent/releases/latest/download/BiliFluent-Intro.mp4',
    poster: '',
    fallbackText: '演示视频随最新正式版发布提供，也可以前往 GitHub Releases 查看下载。',
    releasesUrl: 'https://github.com/Better-Native-APPs/BiliFluent/releases/latest',
  },
)

const videoFailed = ref(false)
const logoUrl = withBase('/logo.png')

function onVideoError() {
  videoFailed.value = true
}
</script>

<template>
  <section class="bf-showcase" aria-label="Product showcase">
    <div class="bf-showcase-card">
      <header class="bf-showcase-header">
        <h2 class="bf-showcase-title">{{ props.title }}</h2>
        <p v-if="props.subtitle" class="bf-showcase-subtitle">{{ props.subtitle }}</p>
      </header>

      <div class="bf-showcase-frame">
        <video
          v-if="!videoFailed"
          class="bf-showcase-video"
          controls
          playsinline
          preload="metadata"
          :src="props.src"
          :poster="props.poster || undefined"
          @error="onVideoError"
        />

        <div v-else class="bf-showcase-fallback">
          <img class="bf-fallback-logo" :src="logoUrl" alt="BiliFluent" width="64" height="64" />
          <p class="bf-fallback-desc">{{ props.fallbackText }}</p>
          <div class="bf-fallback-pills">
            <span>WinUI 3 · Fluent Design</span>
            <span>.NET 11 + libmpv</span>
            <span>x64 &amp; ARM64</span>
          </div>
          <a
            class="bf-fallback-link"
            :href="props.releasesUrl"
            target="_blank"
            rel="noopener noreferrer"
          >
            GitHub Releases →
          </a>
        </div>
      </div>
    </div>
  </section>
</template>

<style scoped>
.bf-showcase {
  max-width: 1152px;
  margin: 40px auto 16px;
  padding: 0 24px;
}

@media (min-width: 640px) {
  .bf-showcase {
    padding: 0 48px;
  }
}

@media (min-width: 960px) {
  .bf-showcase {
    padding: 0 64px;
  }
}

.bf-showcase-card {
  border-radius: 16px;
  padding: 24px;
  background: var(--bf-surface);
  border: 1px solid var(--bf-surface-border);
  box-shadow: var(--bf-surface-shadow);
  backdrop-filter: blur(20px) saturate(140%);
  -webkit-backdrop-filter: blur(20px) saturate(140%);
}

.bf-showcase-header {
  text-align: center;
  margin-bottom: 18px;
}

.bf-showcase-title {
  margin: 0;
  border: none;
  padding: 0;
  font-size: 24px;
  font-weight: 600;
  line-height: 1.3;
  color: var(--vp-c-text-1);
}

.bf-showcase-subtitle {
  margin: 6px 0 0;
  font-size: 14px;
  color: var(--vp-c-text-2);
}

.bf-showcase-frame {
  position: relative;
  width: 100%;
  aspect-ratio: 16 / 9;
  border-radius: 12px;
  overflow: hidden;
  background: var(--vp-c-bg-soft);
  border: 1px solid var(--bf-surface-border);
}

.bf-showcase-video {
  display: block;
  width: 100%;
  height: 100%;
  object-fit: cover;
  background: #0f1419;
}

.bf-showcase-fallback {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 14px;
  width: 100%;
  height: 100%;
  padding: 24px;
  text-align: center;
}

.bf-fallback-logo {
  border-radius: 14px;
}

.bf-fallback-desc {
  margin: 0;
  max-width: 480px;
  font-size: 14px;
  color: var(--vp-c-text-2);
}

.bf-fallback-pills {
  display: flex;
  flex-wrap: wrap;
  justify-content: center;
  gap: 8px;
}

.bf-fallback-pills span {
  padding: 4px 12px;
  border-radius: 999px;
  font-size: 12px;
  font-weight: 500;
  color: var(--vp-c-brand-1);
  background: var(--vp-c-brand-soft);
}

.bf-fallback-link {
  display: inline-flex;
  align-items: center;
  padding: 8px 18px;
  border-radius: 8px;
  font-size: 14px;
  font-weight: 600;
  color: #fff;
  background: var(--vp-c-brand-1);
  text-decoration: none;
  transition: background-color 180ms var(--bf-ease);
}

.bf-fallback-link:hover {
  background: var(--vp-c-brand-2);
  color: #fff;
}
</style>
