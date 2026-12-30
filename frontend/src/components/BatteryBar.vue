<script setup lang="ts">
import { computed } from 'vue'

const props = defineProps<{
  /** State of charge, 0 to 100. */
  value: number | null
  /** Whether the car is charging now; the fill pulses while it is. */
  charging: boolean
  /** Where the server will stop the charge, 0 to 100. */
  stopAt: number
  label: string
}>()

const percent = computed(() => Math.max(0, Math.min(100, props.value ?? 0)))
const stopPercent = computed(() => Math.max(0, Math.min(100, props.stopAt)))
</script>

<template>
  <div
    class="battery-bar"
    :class="{ 'battery-bar--charging': charging }"
    role="progressbar"
    aria-valuemin="0"
    aria-valuemax="100"
    :aria-valuenow="Math.round(percent)"
    :aria-label="label"
  >
    <svg
      class="battery-bar__graphic"
      viewBox="0 0 100 8"
      preserveAspectRatio="none"
      aria-hidden="true"
    >
      <rect class="battery-bar__track" x="0" y="1" width="100" height="6" rx="3" />
      <rect class="battery-bar__fill" x="0" y="1" :width="percent" height="6" rx="3" />
      <line class="battery-bar__stop" :x1="stopPercent" :x2="stopPercent" y1="0" y2="8" />
    </svg>
  </div>
</template>
