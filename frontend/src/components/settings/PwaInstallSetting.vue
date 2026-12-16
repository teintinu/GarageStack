<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { usePwaInstall } from '@/composables/usePwaInstall'
import { isInstalledApp, isIosDevice } from '@/utils/pwa'
import SettingsToggle from '../SettingsToggle.vue'
import SettingsSection from './SettingsSection.vue'

const { t } = useI18n()
const { canInstall, install } = usePwaInstall()
const installed = isInstalledApp()
const ios = isIosDevice()
</script>

<template>
  <SettingsSection :title="t('settings.pwa.title')">
    <div class="settings-toggles">
      <SettingsToggle
        :label="t('settings.pwa.label')"
        :desc="
          installed
            ? t('settings.pwa.installed')
            : ios
              ? t('settings.pwa.iosDesc')
              : t('settings.pwa.desc')
        "
      >
        <template #control>
          <button
            v-if="!installed && canInstall"
            type="button"
            class="btn btn-primary"
            @click="install"
          >
            <font-awesome-icon icon="download" />
            {{ t('settings.pwa.install') }}
          </button>
        </template>
        <template v-if="!installed" #note>
          <p v-if="ios" class="settings-toggle__desc">{{ t('settings.pwa.iosSteps') }}</p>
          <p v-else-if="!canInstall" class="settings-toggle__desc">
            {{ t('settings.pwa.browserSteps') }}
          </p>
        </template>
      </SettingsToggle>
    </div>
  </SettingsSection>
</template>
