<template>
  <div class="attachment-editor">
    <div v-for="(item, index) in model" :key="index" class="attachment-row">
      <el-select
        :model-value="item.type"
        class="col-type"
        :disabled="disabled"
        @update:model-value="(v: AttachmentType) => changeType(index, v)"
      >
        <el-option v-for="t in ATTACHMENT_TYPES" :key="t.value" :label="t.label" :value="t.value" />
      </el-select>

      <el-input-number
        v-if="item.type === 'Item'"
        :model-value="item.id || undefined"
        class="col-id"
        :min="1"
        :max="2147483647"
        :precision="0"
        :controls="false"
        placeholder="道具 TID"
        :disabled="disabled"
        @update:model-value="(v: number | undefined) => update(index, { id: v ?? 0 })"
      />
      <span v-else class="col-id text-muted">货币无需填写 ID</span>

      <el-input-number
        :model-value="item.amount"
        class="col-amount"
        :min="1"
        :max="MAX_AMOUNT"
        :step="1"
        :precision="0"
        :disabled="disabled"
        @update:model-value="(v: number | undefined) => update(index, { amount: v ?? 1 })"
      />
      <el-button :icon="Delete" circle plain type="danger" :disabled="disabled" aria-label="删除附件" @click="remove(index)" />
    </div>

    <el-button :icon="Plus" :disabled="disabled || model.length >= max" @click="add">
      添加附件（{{ model.length }}/{{ max }}）
    </el-button>
  </div>
</template>

<script setup lang="ts">
import { Delete, Plus } from '@element-plus/icons-vue'
import type { AttachmentType, MailAttachment } from '@/api/types'
import { ATTACHMENT_TYPES } from '@/utils/constants'

/** 与后端 MailController.MaxAttachmentAmount 一致 */
const MAX_AMOUNT = 999_999_999

const model = defineModel<MailAttachment[]>({ required: true })

withDefaults(
  defineProps<{
    disabled?: boolean
    max?: number
  }>(),
  { disabled: false, max: 10 },
)

function update(index: number, patch: Partial<MailAttachment>): void {
  model.value = model.value.map((item, i) => (i === index ? { ...item, ...patch } : item))
}

function changeType(index: number, type: AttachmentType): void {
  // 切换类型时清空 ID（货币固定为 0，道具需要重新填写 TID）
  update(index, { type, id: 0 })
}

function add(): void {
  model.value = [...model.value, { type: 'Gold', id: 0, amount: 1000 }]
}

function remove(index: number): void {
  model.value = model.value.filter((_, i) => i !== index)
}
</script>

<style scoped>
.attachment-editor {
  width: 100%;
}

.attachment-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  margin-bottom: 8px;
}

.col-type {
  width: 110px;
}

.col-id {
  flex: 1 1 200px;
  min-width: 160px;
}

.col-amount {
  width: 170px;
}
</style>
