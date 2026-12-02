<script setup lang="ts">
import { computed, ref, useId } from 'vue'
import { geographicZones } from './time-zones'

const zone = defineModel<string>({ required: true })
const id = useId()
const region = ref('popular')
const regions = [
  ['popular', 'Common time zones'], ['America', 'Americas'], ['Europe', 'Europe'],
  ['Africa', 'Africa'], ['Asia', 'Asia'], ['Australia', 'Australia'],
  ['Pacific', 'Pacific'], ['Atlantic', 'Atlantic'], ['Indian', 'Indian Ocean'], ['Antarctica', 'Antarctica']
]
const popular: Record<string, string> = {
  'America/New_York': 'Eastern — New York',
  'America/Chicago': 'Central — Chicago',
  'America/Denver': 'Mountain — Denver',
  'America/Phoenix': 'Arizona — Phoenix',
  'America/Los_Angeles': 'Pacific — Los Angeles',
  'America/Anchorage': 'Alaska — Anchorage',
  'Pacific/Honolulu': 'Hawaii — Honolulu',
  'America/Toronto': 'Toronto',
  'America/Vancouver': 'Vancouver',
  'Europe/London': 'London',
  'Europe/Paris': 'Paris',
  'Europe/Berlin': 'Berlin',
  'Europe/Rome': 'Rome',
  'Europe/Copenhagen': 'Copenhagen',
  'Asia/Dubai': 'Dubai',
  'Asia/Kolkata': 'India — Kolkata',
  'Asia/Singapore': 'Singapore',
  'Asia/Tokyo': 'Tokyo',
  'Australia/Sydney': 'Sydney',
  'Pacific/Auckland': 'Auckland',
  'UTC': 'UTC — Coordinated Universal Time'
}
function label(value: string) {
  return popular[value] ?? (value.split('/').slice(1).join(' / ').replaceAll('_', ' ') || value)
}
const options = computed(() => {
  const list: string[] = region.value === 'popular'
    ? Object.keys(popular)
    : geographicZones.filter(value => value.startsWith(region.value + '/')).sort((a, b) => label(a).localeCompare(label(b)))
  // Preserve the existing selection (including older aliases) while browsing another region.
  return zone.value && !list.includes(zone.value) ? [zone.value, ...list] : list
})
</script>

<template>
  <div class="time-zone-picker">
    <div class="input-label">
      <label :for="id + '-region'">Time zone region</label>
      <select :id="id + '-region'" v-model="region" name="timeZoneRegion">
        <option v-for="[value, name] in regions" :key="value" :value="value">{{ name }}</option>
      </select>
    </div>
    <div class="input-label">
      <label :for="id + '-zone'">Time Zone</label>
      <select :id="id + '-zone'" v-model="zone" name="timeZone" required :aria-describedby="id + '-help'">
        <option v-for="value in options" :key="value" :value="value">{{ label(value) }}</option>
      </select>
    </div>
    <p :id="id + '-help'" class="muted small">Choose the time zone where they live. Doors open at their local midnight. Select a region to see more cities.</p>
  </div>
</template>
