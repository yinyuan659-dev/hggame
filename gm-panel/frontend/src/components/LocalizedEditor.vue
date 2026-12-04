<template>
  <div class="localized-editor">
    <el-tabs v-model="active" type="card" class="lang-tabs">
      <el-tab-pane v-for="lang in LANGS" :key="lang.key" :name="lang.key">
        <template #label>
          <span class="lang-label">
            {{ lang.label }}
            <i v-if="model[lang.key]?.trim()" class="dot" title="已填写"></i>
          </span>
        </template>
      </el-tab-pane>
    </el-tabs>
    <el-input
      :model-value="model[active]"
      :type="multiline ? 'textarea' : 'text'"
      :rows="rows"
      :maxlength="maxlength"
      :placeholder="`${placeholder}（${activeLabel}）`"
      :disabled="disabled"
      show-word-limit
      @update:model-value="onInput"
    />
  </div>
</template>

<script setup lang="ts">
import { computed, ref } from 'vue'
import type { LangKey, LocalizedText } from '@/api/types'
import { LANGS } from '@/utils/constants'

const model = defineModel<LocalizedText>({ required: true })

withDefaults(
  defineProps<{
    multiline?: boolean
    rows?: number
    maxlength?: number
    placeholder?: string
    disabled?: boolean
  }>(),
  { multiline: false, rows: 5, maxlength: 200, placeholder: '请输入', disabled: false },
)

const active = ref<LangKey>('zhCN')
const activeLabel = computed(() => LANGS.find((l) => l.key === active.value)?.label ?? '')

function onInput(value: string): void {
  model.value = { ...model.value, [active.value]: value }
}
</script>

<style scoped>
.localized-editor {
  width: 100%;
}

.lang-tabs :deep(.el-tabs__header) {
  margin-bottom: 8px;
}

.lang-tabs :deep(.el-tabs__content) {
  display: none;
}

.lang-label {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.dot {
  display: inline-block;
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: var(--el-color-success);
}
</style>
