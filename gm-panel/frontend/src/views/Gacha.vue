<template>
  <div class="page">
    <el-card shadow="never" class="page-card">
      <div class="toolbar">
        <span class="text-muted">共 {{ banners.length }} 个卡池。概率以万分比保存（10000 = 100%），单抽与十连分别配置。</span>
        <span class="spacer"></span>
        <el-button :icon="Refresh" @click="load">刷新</el-button>
        <el-button v-if="auth.canWrite" type="primary" :icon="Plus" @click="openEdit()">新增卡池</el-button>
      </div>

      <el-table v-loading="loading" :data="banners" row-key="gachaTid" empty-text="还没有配置卡池">
        <el-table-column type="expand">
          <template #default="{ row }: { row: GachaBannerItem }">
            <div class="rate-preview">
              <div v-for="ct in COUNT_TYPES" :key="ct.value" class="rate-block">
                <div class="rate-title">{{ ct.label }}概率</div>
                <el-table :data="ratesOf(row.rates, ct.value)" size="small" border empty-text="未配置">
                  <el-table-column label="类型" width="100">
                    <template #default="{ row: r }: { row: GachaRateItem }">{{ optionLabel(GACHA_REWARD_TYPES, r.rewardType) }}</template>
                  </el-table-column>
                  <el-table-column label="品质" width="80">
                    <template #default="{ row: r }: { row: GachaRateItem }">{{ r.qualityValue }} 星</template>
                  </el-table-column>
                  <el-table-column label="概率" width="100" align="right">
                    <template #default="{ row: r }: { row: GachaRateItem }">{{ formatRate(r.rate) }}</template>
                  </el-table-column>
                  <el-table-column label="UP 占比" width="100" align="right">
                    <template #default="{ row: r }: { row: GachaRateItem }">{{ r.pickUpRate > 0 ? formatRate(r.pickUpRate) : '-' }}</template>
                  </el-table-column>
                </el-table>
              </div>
            </div>
          </template>
        </el-table-column>
        <el-table-column prop="gachaTid" label="卡池 TID" width="100" />
        <el-table-column prop="name" label="名称" min-width="160" show-overflow-tooltip />
        <el-table-column label="类型" width="100">
          <template #default="{ row }: { row: GachaBannerItem }">
            <el-tag size="small" :type="row.gachaType === 'PICKUP' ? 'warning' : 'info'">{{ optionLabel(GACHA_TYPES, row.gachaType) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="单抽消耗" min-width="170">
          <template #default="{ row }: { row: GachaBannerItem }">{{ costText(row) }}</template>
        </el-table-column>
        <el-table-column label="保底" width="90">
          <template #default="{ row }: { row: GachaBannerItem }">{{ row.pityGachaPoint > 0 ? `${row.pityGachaPoint} 抽` : '无' }}</template>
        </el-table-column>
        <el-table-column label="开放时间" min-width="210">
          <template #default="{ row }: { row: GachaBannerItem }">
            <span v-if="!row.startAt && !row.endAt" class="text-muted">长期开放</span>
            <span v-else>{{ formatDate(row.startAt, '不限') }} ~ {{ formatDate(row.endAt, '不限') }}</span>
          </template>
        </el-table-column>
        <el-table-column prop="sortOrder" label="排序" width="70" />
        <el-table-column label="状态" width="90">
          <template #default="{ row }: { row: GachaBannerItem }">
            <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small" :effect="row.isEnabled ? 'dark' : 'light'">
              {{ row.isEnabled ? '开启' : '关闭' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column v-if="auth.canWrite" label="操作" width="120" fixed="right">
          <template #default="{ row }: { row: GachaBannerItem }">
            <el-button link type="primary" @click="openEdit(row)">编辑</el-button>
            <el-button link type="danger" @click="remove(row)">删除</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-dialog v-model="dialog.visible" :title="dialog.isEdit ? `编辑卡池 ${dialog.form.gachaTid}` : '新增卡池'" width="860px" top="6vh" :close-on-click-modal="false">
      <el-form ref="formRef" :model="dialog.form" :rules="rules" label-width="110px">
        <el-row :gutter="16">
          <el-col :xs="24" :sm="12">
            <el-form-item label="卡池 TID" prop="gachaTid">
              <el-input-number v-model="dialog.form.gachaTid" :min="1" :max="2147483647" :precision="0" :controls="false" :disabled="dialog.isEdit" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="卡池名称" prop="name">
              <el-input v-model="dialog.form.name" maxlength="60" show-word-limit />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="卡池类型" prop="gachaType">
              <el-select v-model="dialog.form.gachaType" style="width: 100%">
                <el-option v-for="t in GACHA_TYPES" :key="t.value" :label="t.label" :value="t.value" />
              </el-select>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="消耗方式" prop="useCurrencyType">
              <el-select v-model="dialog.form.useCurrencyType" style="width: 100%">
                <el-option v-for="t in GACHA_CURRENCY_TYPES" :key="t.value" :label="t.label" :value="t.value" />
              </el-select>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="抽卡券道具 TID" prop="useItemTid">
              <el-input-number v-model="dialog.form.useItemTid" :min="0" :max="2147483647" :precision="0" :controls="false" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="单抽消耗券数" prop="useItemCount">
              <el-input-number v-model="dialog.form.useItemCount" :min="0" :max="9999" :precision="0" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="单抽消耗钻石" prop="useDiamondCount">
              <el-input-number v-model="dialog.form.useDiamondCount" :min="0" :max="999999" :precision="0" :disabled="dialog.form.useCurrencyType === 'ITEM'" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="保底抽数" prop="pityGachaPoint">
              <el-input-number v-model="dialog.form.pityGachaPoint" :min="0" :max="9999" :precision="0" style="width: 100%" />
              <div class="text-muted form-tip">0 表示无保底</div>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="最大抽取次数" prop="maxGachaCount">
              <el-input-number v-model="dialog.form.maxGachaCount" :min="0" :max="999999" :precision="0" style="width: 100%" />
              <div class="text-muted form-tip">0 表示不限</div>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="显示排序" prop="sortOrder">
              <el-input-number v-model="dialog.form.sortOrder" :min="0" :max="999999" :precision="0" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="16">
            <el-form-item label="开放时间" prop="period">
              <el-date-picker v-model="dialog.period" type="datetimerange" start-placeholder="开始时间" end-placeholder="结束时间" range-separator="至" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="8">
            <el-form-item label="开启卡池">
              <el-switch v-model="dialog.form.isEnabled" />
            </el-form-item>
          </el-col>
        </el-row>
      </el-form>

      <el-tabs v-model="dialog.countType" class="rate-tabs">
        <el-tab-pane v-for="ct in COUNT_TYPES" :key="ct.value" :name="ct.value">
          <template #label>
            {{ ct.label }}概率
            <el-tag :type="sumOk(ct.value) ? 'success' : 'danger'" size="small" class="sum-tag">合计 {{ formatRate(sumOf(ct.value)) }}</el-tag>
          </template>
        </el-tab-pane>
      </el-tabs>
      <el-table :data="currentRates" size="small" border empty-text="尚未添加概率项">
        <el-table-column label="奖励类型" min-width="140">
          <template #default="{ row }: { row: GachaRateItem }">
            <el-select v-model="row.rewardType" size="small">
              <el-option v-for="t in GACHA_REWARD_TYPES" :key="t.value" :label="t.label" :value="t.value" />
            </el-select>
          </template>
        </el-table-column>
        <el-table-column label="品质（星）" width="150">
          <template #default="{ row }: { row: GachaRateItem }">
            <el-input-number v-model="row.qualityValue" :min="1" :max="5" :precision="0" size="small" />
          </template>
        </el-table-column>
        <el-table-column label="概率（%）" width="170">
          <template #default="{ row }: { row: GachaRateItem }">
            <el-input-number
              :model-value="row.rate / 100"
              :min="0"
              :max="100"
              :precision="2"
              :step="0.5"
              size="small"
              @update:model-value="(v: number | undefined) => (row.rate = Math.round((v ?? 0) * 100))"
            />
          </template>
        </el-table-column>
        <el-table-column label="UP 占比（%）" width="170">
          <template #default="{ row }: { row: GachaRateItem }">
            <el-input-number
              :model-value="row.pickUpRate / 100"
              :min="0"
              :max="100"
              :precision="2"
              :step="5"
              size="small"
              @update:model-value="(v: number | undefined) => (row.pickUpRate = Math.round((v ?? 0) * 100))"
            />
          </template>
        </el-table-column>
        <el-table-column label="" width="60" align="center">
          <template #default="{ row }: { row: GachaRateItem }">
            <el-button :icon="Delete" link type="danger" @click="removeRate(row)" />
          </template>
        </el-table-column>
      </el-table>
      <div class="rate-actions">
        <el-button :icon="Plus" size="small" @click="addRate">添加概率项</el-button>
        <el-button v-if="dialog.countType === 'TENTH'" size="small" @click="copyOnceToTenth">复制单抽概率</el-button>
        <span class="text-muted form-tip">
          「概率」为抽到该类型该品质的概率，同一抽取方式下合计必须等于 100%；「UP 占比」为该品质内出 UP 目标的比例。
        </span>
      </div>

      <template #footer>
        <el-button @click="dialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="saving" @click="submit">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { ElMessage, ElMessageBox, type FormInstance, type FormRules } from 'element-plus'
import { Delete, Plus, Refresh } from '@element-plus/icons-vue'
import { createGachaBanner, deleteGachaBanner, listGachaBanners, updateGachaBanner } from '@/api/gameConfig'
import type { GachaBannerInput, GachaBannerItem, GachaCountType, GachaRateItem } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { GACHA_CURRENCY_TYPES, GACHA_REWARD_TYPES, GACHA_TYPES, optionLabel } from '@/utils/constants'
import { formatDate, formatNumber, formatRate, toIso } from '@/utils/format'

const RATE_TOTAL = 10000

const COUNT_TYPES: { value: GachaCountType; label: string }[] = [
  { value: 'ONCE', label: '单抽' },
  { value: 'TENTH', label: '十连' },
]

const auth = useAuthStore()

const loading = ref(false)
const saving = ref(false)
const banners = ref<GachaBannerItem[]>([])

function emptyForm(): GachaBannerInput {
  return {
    gachaTid: 1,
    name: '',
    gachaType: 'NORMAL',
    useCurrencyType: 'ALL',
    useItemTid: 0,
    useItemCount: 1,
    useDiamondCount: 0,
    pityGachaPoint: 0,
    maxGachaCount: 0,
    startAt: null,
    endAt: null,
    isEnabled: true,
    sortOrder: 0,
    rates: [],
  }
}

const formRef = ref<FormInstance>()
const dialog = reactive<{
  visible: boolean
  isEdit: boolean
  form: GachaBannerInput
  period: [Date, Date] | null
  countType: GachaCountType
}>({
  visible: false,
  isEdit: false,
  form: emptyForm(),
  period: null,
  countType: 'ONCE',
})

const rules: FormRules = {
  gachaTid: [{ required: true, message: '请输入卡池 TID', trigger: 'blur' }],
  name: [{ required: true, whitespace: true, message: '请输入卡池名称', trigger: 'blur' }],
  useItemTid: [
    {
      validator: (_rule, value: number | undefined, callback) => {
        if (dialog.form.useCurrencyType === 'ITEM' && !(value && value > 0)) callback(new Error('消耗方式为道具时必须填写抽卡券 TID'))
        else callback()
      },
      trigger: 'blur',
    },
  ],
  period: [
    {
      validator: (_rule, _value, callback) => {
        const p = dialog.period
        if (p && p[1].getTime() <= p[0].getTime()) callback(new Error('结束时间必须晚于开始时间'))
        else callback()
      },
      trigger: 'change',
    },
  ],
}

function ratesOf(rates: GachaRateItem[], countType: GachaCountType): GachaRateItem[] {
  return rates.filter((r) => r.countType === countType)
}

const currentRates = computed(() => ratesOf(dialog.form.rates, dialog.countType))

function sumOf(countType: GachaCountType): number {
  return ratesOf(dialog.form.rates, countType).reduce((sum, r) => sum + r.rate, 0)
}

function sumOk(countType: GachaCountType): boolean {
  return sumOf(countType) === RATE_TOTAL
}

function costText(row: GachaBannerItem): string {
  const parts: string[] = []
  if (row.useItemTid > 0 && row.useItemCount > 0) parts.push(`券[${row.useItemTid}] ×${row.useItemCount}`)
  if (row.useCurrencyType !== 'ITEM' && row.useDiamondCount > 0) parts.push(`钻石 ×${formatNumber(row.useDiamondCount)}`)
  return parts.length ? parts.join(' 或 ') : '免费'
}

async function load(): Promise<void> {
  loading.value = true
  try {
    banners.value = await listGachaBanners()
  } catch {
    // 错误提示已由 http 层给出；保留当前列表
  } finally {
    loading.value = false
  }
}

function openEdit(row?: GachaBannerItem): void {
  dialog.isEdit = !!row
  dialog.countType = 'ONCE'
  if (row) {
    const { updatedAt: _updatedAt, ...rest } = row
    dialog.form = { ...rest, rates: row.rates.map((r) => ({ ...r })) }
    dialog.period = row.startAt && row.endAt ? [new Date(row.startAt), new Date(row.endAt)] : null
  } else {
    const form = emptyForm()
    form.gachaTid = banners.value.reduce((max, b) => Math.max(max, b.gachaTid), 0) + 1
    dialog.form = form
    dialog.period = null
  }
  dialog.visible = true
  formRef.value?.clearValidate()
}

function addRate(): void {
  dialog.form.rates.push({ countType: dialog.countType, rewardType: 'CHARACTER', qualityValue: 3, rate: 0, pickUpRate: 0 })
}

function removeRate(row: GachaRateItem): void {
  dialog.form.rates = dialog.form.rates.filter((r) => r !== row)
}

function copyOnceToTenth(): void {
  const once = ratesOf(dialog.form.rates, 'ONCE').map((r) => ({ ...r, countType: 'TENTH' as const }))
  dialog.form.rates = [...ratesOf(dialog.form.rates, 'ONCE'), ...once]
}

/** 返回概率配置的第一个问题，没有问题返回空串 */
function rateError(): string {
  for (const ct of COUNT_TYPES) {
    const list = ratesOf(dialog.form.rates, ct.value)
    if (list.length === 0) return `请配置${ct.label}概率`
    const keys = list.map((r) => `${r.rewardType}-${r.qualityValue}`)
    if (new Set(keys).size !== keys.length) return `${ct.label}概率中存在重复的「类型 + 品质」项`
    if (!sumOk(ct.value)) return `${ct.label}概率合计为 ${formatRate(sumOf(ct.value))}，必须等于 100%`
  }
  return ''
}

async function submit(): Promise<void> {
  if (!formRef.value) return
  const valid = await formRef.value.validate().catch(() => false)
  if (!valid) return

  const problem = rateError()
  if (problem) {
    ElMessage.error(problem)
    return
  }

  const payload: GachaBannerInput = {
    ...dialog.form,
    name: dialog.form.name.trim(),
    useDiamondCount: dialog.form.useCurrencyType === 'ITEM' ? 0 : dialog.form.useDiamondCount,
    startAt: dialog.period ? toIso(dialog.period[0]) : null,
    endAt: dialog.period ? toIso(dialog.period[1]) : null,
  }

  saving.value = true
  try {
    if (dialog.isEdit) await updateGachaBanner(payload.gachaTid, payload)
    else await createGachaBanner(payload)
    ElMessage.success('卡池配置已保存')
    dialog.visible = false
    await load()
  } catch {
    // 错误提示已由 http 层给出，保留弹窗便于修改
  } finally {
    saving.value = false
  }
}

async function remove(row: GachaBannerItem): Promise<void> {
  try {
    await ElMessageBox.confirm(`确定删除卡池「${row.name}」（TID ${row.gachaTid}）及其概率配置吗？此操作不可恢复。`, '删除卡池', { type: 'warning' })
  } catch {
    return // 用户取消
  }
  try {
    await deleteGachaBanner(row.gachaTid)
    ElMessage.success('卡池已删除')
    await load()
  } catch {
    // 错误提示已由 http 层给出
  }
}

onMounted(load)
</script>

<style scoped>
.rate-preview {
  display: flex;
  flex-wrap: wrap;
  gap: 24px;
  padding: 8px 16px 8px 48px;
}

.rate-block {
  flex: 0 1 400px;
  min-width: 280px;
}

.rate-title {
  margin-bottom: 8px;
  font-weight: 600;
}

.rate-tabs {
  margin-top: 4px;
}

.rate-tabs :deep(.el-tabs__content) {
  display: none;
}

.sum-tag {
  margin-left: 6px;
}

.rate-actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  margin-top: 10px;
}

.form-tip {
  font-size: 12px;
  line-height: 1.5;
}
</style>
