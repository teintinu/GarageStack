<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { usePwaInstall } from '@/composables/usePwaInstall'
import { isFirefoxDesktop, isInstalledApp, isIosDevice, isMacSafari } from '@/utils/pwa'
import SettingsSection from './SettingsSection.vue'

const { t } = useI18n()
const { canInstall, install } = usePwaInstall()
const installed = isInstalledApp()
const ios = isIosDevice()
const macSafari = isMacSafari()
const firefox = isFirefoxDesktop()

const steps = computed(() => {
  if (installed) return ''
  if (ios) return t('settings.pwa.iosSteps')
  if (firefox) return t('settings.pwa.firefoxSteps')
  if (macSafari) return t('settings.pwa.safariMacSteps')
  if (!canInstall.value) return t('settings.pwa.browserSteps')
  return ''
})
</script>

<template>
  <SettingsSection :title="t('settings.pwa.title')">
    <div class="settings-toggle">
      <div class="settings-toggle__info">
        <span class="settings-toggle__label">{{ t('settings.pwa.label') }}</span>
        <span class="settings-toggle__desc text-muted">
          {{
            installed
              ? t('settings.pwa.installed')
              : ios
                ? t('settings.pwa.iosDesc')
                : t('settings.pwa.desc')
          }}
        </span>
        <span v-if="steps" class="settings-toggle__desc text-muted">{{ steps }}</span>
      </div>
      <div v-if="!installed && canInstall" class="settings-toggle__control">
        <button type="button" class="btn btn-primary" @click="install">
          <font-awesome-icon icon="download" />
          {{ t('settings.pwa.install') }}
        </button>
      </div>
    </div>
  </SettingsSection>
</template>
