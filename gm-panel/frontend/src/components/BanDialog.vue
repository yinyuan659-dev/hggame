<template>
  <el-dialog v-model="visible" title="封禁玩家" width="520px" :close-on-click-modal="false" @closed="reset">
    <el-form ref="formRef" :model="form" :rules="rules" label-width="90px">
      <el-form-item label="玩家 UID" prop="userUid">
        <el-input v-model.trim="form.userUid" :disabled="lockUid" placeholder="请输入玩家 UID（UserUID）" />
        <div v-if="playerName" class="text-muted">昵称：{{ playerName }}</div>
      </el-form-item>
      <el-form-item label="封禁时长" prop="preset">
        <el-radio-group v-model="form.preset">
          <el-radio-button v-for="p in PRESETS" :key="p.value" :value="p.value">{{ p.label }}</el-radio-button>
        </el-radio-group>
      </el-form-item>
      <el-form-item v-if="form.preset === 'custom'" label="解封时间" prop="customEndAt">
        <el-date-picker
          v-model="form.customEndAt"
          type="datetime"
          placeholder="选择解封时间"
          :disabled-date="isPastDate"
          style="width: 100%"
        />
      </el-form-item>
      <el-form-item label="封禁原因" prop="reason">
        <el-input v-model="form.reason" type="textarea" :rows="3" maxlength="200" show-word-limit placeholder="请填写封禁原因（会写入操作日志）" />
      </el-form-item>
    </el-form>
    <template #footer>
      <el-button @click="visible = false">取消</el-button>
      <el-button type="danger" :loading="submitting" @click="submit">确认封禁</el-button>
    </template>
  </el-dialog>
</template>

<script setup lang="ts">
import { reactive, ref, watch } from 'vue'
import dayjs from 'dayjs'
import { ElMessage, type FormInstance, type FormRules } from 'element-plus'
import { banPlayer } from '@/api/bans'

type Preset = '1h' | '1d' | '3d' | '7d' | '30d' | 'forever' | 'custom'

const PRESETS: { value: Preset; label: string; hours?: number }[] = [
  { value: '1h', label: '1小时', hours: 1 },
  { value: '1d', label: '1天', hours: 24 },
  { value: '3d', label: '3天', hours: 72 },
  { value: '7d', label: '7天', hours: 168 },
  { value: '30d', label: '30天', hours: 720 },
  { value: 'forever', label: '永久' },
  { value: 'custom', label: '自定义' },
]

const visible = defineModel<boolean>({ required: true })

const props = withDefaults(
  defineProps<{
    /** 传入则锁定 UID 不可改（从玩家详情/列表发起时） */
    userUid?: string
    playerName?: string
  }>(),
  { userUid: '', playerName: '' },
)

const emit = defineEmits<{ success: [] }>()

const formRef = ref<FormInstance>()
const submitting = ref(false)
const lockUid = ref(false)

const form = reactive({
  userUid: '',
  preset: '1d' as Preset,
  customEndAt: null as Date | null,
  reason: '',
})

const rules: FormRules = {
  userUid: [
    { required: true, message: '请输入玩家 UID', trigger: 'blur' },
    { pattern: /^\d{1,19}$/, message: 'UID 只能是数字', trigger: 'blur' },
  ],
  customEndAt: [
    {
      validator: (_rule, value: Date | null, callback) => {
        if (!value) callback(new Error('请选择解封时间'))
        else if (value.getTime() <= Date.now()) callback(new Error('解封时间必须晚于当前时间'))
        else callback()
      },
      trigger: 'change',
    },
  ],
  reason: [{ required: true, whitespace: true, message: '请填写封禁原因', trigger: 'blur' }],
}

watch(visible, (open) => {
  if (open) {
    form.userUid = props.userUid
    lockUid.value = !!props.userUid
  }
})

function isPastDate(date: Date): boolean {
  return dayjs(date).isBefore(dayjs().startOf('day'))
}

function reset(): void {
  form.userUid = ''
  form.preset = '1d'
  form.customEndAt = null
  form.reason = ''
  formRef.value?.clearValidate()
}

function resolveEndAt(): string | null {
  if (form.preset === 'forever') return null
  if (form.preset === 'custom') return form.customEndAt ? form.customEndAt.toISOString() : null
  const hours = PRESETS.find((p) => p.value === form.preset)?.hours ?? 24
  return dayjs().add(hours, 'hour').toISOString()
}

async function submit(): Promise<void> {
  if (!formRef.value) return
  const valid = await formRef.value.validate().catch(() => false)
  if (!valid) return

  submitting.value = true
  try {
    await banPlayer({ userUid: form.userUid, endAt: resolveEndAt(), reason: form.reason.trim() })
    ElMessage.success('封禁成功')
    visible.value = false
    emit('success')
  } catch {
    // 错误提示已由 http 层给出，保留弹窗便于修改后重试
  } finally {
    submitting.value = false
  }
}
</script>
