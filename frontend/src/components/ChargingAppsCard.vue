<script setup lang="ts">
import '@/assets/chargingApps.css'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import ConfirmButton from './ConfirmButton.vue'
import { chargingAppsApi, type ChargingApp } from '@/services/chargingAppsApi'
import { useUiSettingsStore } from '@/stores/settingsUi'
import { useErrorMessage } from '@/composables/useErrorMessage'
import { formatCurrency, currencySymbol } from '@/utils/currency'
import { formatNumber } from '@/utils/format'
import { parseDecimalText } from '@/utils/parseDecimal'

const props = defineProps<{ vin: string | null }>()
const { t } = useI18n()
const settings = useUiSettingsStore()
const errorMessage = useErrorMessage()
const apps = ref<ChargingApp[]>([])
const loading = ref(false)
const formOpen = ref(false)
const editingId = ref<number | null>(null)
const name = ref('')
const creditText = ref('')
const saving = ref(false)
const error = ref<string | null>(null)
const currency = computed(() => settings.effectiveCurrency)

async function load() {
  if (!props.vin) {
    apps.value = []
    return
  }
  loading.value = true
  try {
    apps.value = await chargingAppsApi.list(props.vin)
  } catch (e) {
    error.value = errorMessage(e)
  } finally {
    loading.value = false
  }
}

watch(() => props.vin, load, { immediate: true })

function startAdd() {
  editingId.value = null
  name.value = ''
  creditText.value = '0'
  error.value = null
  formOpen.value = true
}

function startEdit(app: ChargingApp) {
  editingId.value = app.id
  name.value = app.name
  creditText.value = formatNumber(app.credit, 2)
  error.value = null
  formOpen.value = true
}

function closeForm() {
  if (saving.value) return
  formOpen.value = false
  editingId.value = null
}

async function save() {
  if (!props.vin || saving.value) return
  error.value = null
  const trimmed = name.value.trim()
  if (!trimmed) {
    error.value = t('chargeHistory.apps.nameRequired')
    return
  }
  const credit = parseDecimalText(creditText.value)
  if (credit < 0) {
    error.value = t('chargeHistory.apps.creditInvalid')
    return
  }
  saving.value = true
  try {
    if (editingId.value === null) {
      await chargingAppsApi.create(props.vin, { name: trimmed, credit })
    } else {
      await chargingAppsApi.update(props.vin, editingId.value, { name: trimmed, credit })
    }
    await load()
    formOpen.value = false
    editingId.value = null
  } catch (e) {
    error.value = errorMessage(e)
  } finally {
    saving.value = false
  }
}

async function remove(app: ChargingApp) {
  if (!props.vin) return
  error.value = null
  try {
    await chargingAppsApi.remove(props.vin, app.id)
    await load()
  } catch (e) {
    error.value = errorMessage(e)
  }
}
</script>

<template>
  <section class="card charging-apps">
    <div class="charging-apps__head">
      <h2>{{ t('chargeHistory.apps.title') }}</h2>
      <button type="button" class="btn btn-secondary btn-sm" @click="startAdd">
        <font-awesome-icon icon="plus" />
        {{ t('chargeHistory.apps.add') }}
      </button>
    </div>

    <form v-if="formOpen" class="charging-apps__form" @submit.prevent="save">
      <div class="form-group">
        <label for="charging-app-name">{{ t('chargeHistory.apps.name') }}</label>
        <input
          id="charging-app-name"
          v-model="name"
          type="text"
          class="form-control"
          maxlength="100"
          required
        />
      </div>
      <div class="form-group">
        <label for="charging-app-credit">{{
          t('chargeHistory.apps.credit', { currency: currencySymbol(currency) })
        }}</label>
        <input
          id="charging-app-credit"
          v-model="creditText"
          type="text"
          inputmode="decimal"
          class="form-control"
        />
      </div>
      <div class="charging-apps__form-actions">
        <button type="submit" class="btn btn-primary btn-sm" :disabled="saving">
          {{ t('chargeHistory.apps.save') }}
        </button>
        <button type="button" class="btn btn-outline-secondary btn-sm" @click="closeForm">
          {{ t('common.cancel') }}
        </button>
      </div>
    </form>

    <p v-if="error" class="text-danger text-sm" role="alert">{{ error }}</p>
    <p v-else-if="loading && apps.length === 0" class="text-muted text-sm">
      {{ t('common.loading') }}
    </p>
    <p v-else-if="apps.length === 0" class="text-muted text-sm">
      {{ t('chargeHistory.apps.empty') }}
    </p>
    <ul v-else class="charging-apps__list">
      <li v-for="app in apps" :key="app.id" class="charging-apps__item">
        <div class="charging-apps__item-info">
          <strong>{{ app.name }}</strong>
          <span class="text-muted text-sm">
            {{
              t('chargeHistory.apps.creditValue', { amount: formatCurrency(app.credit, currency) })
            }}
          </span>
        </div>
        <div class="charging-apps__item-actions">
          <button type="button" class="btn btn-secondary btn-sm" @click="startEdit(app)">
            <font-awesome-icon icon="pen-to-square" />
            {{ t('chargeHistory.editManual') }}
          </button>
          <ConfirmButton
            class="btn btn-outline-secondary btn-sm"
            icon="trash"
            :aria-label="t('chargeHistory.apps.remove')"
            :confirm-label="t('chargeHistory.apps.confirmRemove')"
            @confirm="remove(app)"
          />
        </div>
      </li>
    </ul>
  </section>
</template>
