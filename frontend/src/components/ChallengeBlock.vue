<script setup lang="ts">
import { ref } from 'vue'
import type { Block } from '../api'
type Challenge = Extract<Block, { type: 'trivia' | 'poll' | 'riddle' }>
const props = defineProps<{ block: Challenge; busy: boolean; feedback?:string }>()
const emit = defineEmits<{ answer: [id: string, answer: { choiceId?: string; textAnswer?: string }] }>()
const answer = ref(props.block.selectedChoice ?? '')
function submit() { emit('answer', props.block.id, props.block.type === 'riddle' ? { textAnswer: answer.value } : { choiceId: answer.value }) }
</script>
<template>
  <form @submit.prevent="submit" class="challenge">
    <p class="eyebrow">{{ block.type === 'poll' ? 'Your choice' : block.type === 'riddle' ? 'A little riddle' : 'Winter trivia' }}</p>
    <fieldset :disabled="busy || block.completed || block.attemptsRemaining === 0">
      <legend>{{ block.prompt }}</legend>
      <template v-if="block.choices">
        <label v-for="choice in block.choices" :key="choice.id" class="choice" :class="{ chosen: (block.completed ? block.selectedChoice : answer) === choice.id }">
          <input type="radio" :name="block.id" :value="choice.id" v-model="answer"/> {{ choice.label }}
        </label>
      </template>
      <label v-else class="input-label">Your answer<input v-model="answer" type="text" maxlength="256" autocomplete="off" /></label>
    </fieldset>
    <p v-if="feedback && !block.completed" role="status" class="challenge-feedback">{{ feedback }}</p>
    <p v-if="block.completed" role="status" class="success">✓ {{ block.type === 'poll' ? 'Your choice is saved!' : 'You got it!' }}</p>
    <template v-else>
      <p v-if="block.hint" class="hint">Hint: {{ block.hint }}</p>
      <p v-if="block.attemptsRemaining === 0" class="hint">No attempts left. Ask the calendar owner for help.</p>
      <button v-else class="primary" :disabled="busy || !answer.trim()" type="submit">{{ busy ? 'Saving…' : 'Submit answer' }}</button>
      <span v-if="block.attemptsRemaining !== undefined" class="muted small">{{ block.attemptsRemaining }} {{ block.attemptsRemaining === 1 ? 'attempt' : 'attempts' }} left</span>
      <p v-if="block.hasReward" class="locked-surprise">◇ A surprise is waiting for you.</p>
    </template>
  </form>
</template>
