<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import DetailModal from './DetailModal.vue'
import CommandButton from './CommandButton.vue'
import CommandFeedback from './CommandFeedback.vue'
import { useConnection } from '@/composables/useConnection'
import { useVehicleCommand } from '@/composables/useVehicleCommand'

const props = defineProps<{
  vin: string | null
  /** The current limit the car reports: 6A, 8A, 16A or Max. */
  limit: string | null
  /** Whether this car takes a charge current limit. */
  canSet: boolean
}>()

const { t } = useI18n()
const connection = useConnection()
const { sending, lastResult, isPending, pendingState, send } = useVehicleCommand()

const open = ref(false)

const LIMITS = ['6A', '8A', '16A', 'MAX'] as const

const activeLimit = computed(() => props.limit?.toUpperCase() ?? null)
const buttonLabel = computed(() => (activeLimit.value === 'MAX' ? 'Max' : activeLimit.value))
const canShow = computed(
  () => props.canSet && connection.reachable && props.vin !== null && buttonLabel.value !== null,
)

const options = computed(() =>
  LIMITS.map((value) => ({
    value,
    label: value === 'MAX' ? 'Max' : value,
    active: activeLimit.value === value,
  })),
)

async function choose(value: string) {
  if (activeLimit.value === value) {
    open.value = false
    return
  }
  await send(props.vin, 'charge-limit', value, {
    isConfirmed: (snapshot) => snapshot.chargeCurrentLimit?.toUpperCase() === value,
    onConfirmed: () => {
      open.value = false
    },
  })
}
</script>

<template>
  <button
    v-if="canShow"
    type="button"
    class="btn btn-sm btn-outline-secondary charge-limit-button"
    :aria-label="`${t('control.chargeLimit')}: ${buttonLabel}`"
    @click="open = true"
  >
    {{ buttonLabel }}
  </button>

  <DetailModal :open="open" :title="t('home.chargeSpeed')" @close="open = false">
    <div class="modal-btn-group">
      <CommandButton
        v-for="option in options"
        :key="option.value"
        :class="option.active ? 'btn-success' : 'btn-outline-secondary'"
        :aria-pressed="option.active"
        :pending="isPending('charge-limit')"
        :sending="sending === 'charge-limit'"
        :show-pending-label="false"
        :label="option.label"
        @click="choose(option.value)"
      />
    </div>
    <CommandFeedback
      command="charge-limit"
      :pending="pendingState('charge-limit')"
      :last-result="lastResult"
    />
  </DetailModal>
</template>
