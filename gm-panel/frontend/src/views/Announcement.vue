<template>
  <div class="page">
    <el-card shadow="never" class="page-card">
      <el-tabs v-model="activeTab">
        <!-- 公告管理 -->
        <el-tab-pane label="公告管理" name="announcements">
          <div class="toolbar">
            <el-select v-model="query.type" placeholder="全部类型" clearable @change="search">
              <el-option v-for="t in ANNOUNCEMENT_TYPES" :key="t.value" :label="t.label" :value="t.value" />
            </el-select>
            <el-select v-model="query.published" placeholder="全部状态" clearable @change="search">
              <el-option label="已发布" value="true" />
              <el-option label="未发布" value="false" />
            </el-select>
            <el-button :icon="Refresh" @click="load">刷新</el-button>
            <span class="spacer"></span>
            <el-button v-if="auth.canWrite" type="primary" :icon="Plus" @click="openEdit()">新建公告</el-button>
          </div>

          <el-table v-loading="loading" :data="rows" empty-text="还没有公告">
            <el-table-column label="类型" width="80">
              <template #default="{ row }: { row: AnnouncementItem }">
                <el-tag :type="typeMeta(row.type).tag" size="small">{{ typeMeta(row.type).label }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column label="标题" min-width="220" show-overflow-tooltip>
              <template #default="{ row }: { row: AnnouncementItem }">
                <el-tag v-if="row.priority > 0" type="danger" size="small" class="pin">置顶 {{ row.priority }}</el-tag>
                {{ pickLocalized(row.title) }}
              </template>
            </el-table-column>
            <el-table-column label="语言" width="90">
              <template #default="{ row }: { row: AnnouncementItem }">{{ filledLangCount(row.title) }} / {{ LANGS.length }}</template>
            </el-table-column>
            <el-table-column label="展示时间" min-width="300">
              <template #default="{ row }: { row: AnnouncementItem }">
                {{ formatDateTime(row.startAt) }} ~ {{ formatDateTime(row.endAt, '长期') }}
              </template>
            </el-table-column>
            <el-table-column label="状态" width="110">
              <template #default="{ row }: { row: AnnouncementItem }">
                <el-tag :type="displayStatus(row).type" size="small" :effect="displayStatus(row).dark ? 'dark' : 'light'">
                  {{ displayStatus(row).label }}
                </el-tag>
              </template>
            </el-table-column>
            <el-table-column prop="createdBy" label="创建人" width="110" show-overflow-tooltip />
            <el-table-column label="更新时间" width="170">
              <template #default="{ row }: { row: AnnouncementItem }">{{ formatDateTime(row.updatedAt) }}</template>
            </el-table-column>
            <el-table-column label="操作" :width="auth.canWrite ? 190 : 80" fixed="right">
              <template #default="{ row }: { row: AnnouncementItem }">
                <template v-if="auth.canWrite">
                  <el-button link :type="row.isPublished ? 'warning' : 'success'" @click="togglePublish(row)">
                    {{ row.isPublished ? '撤回' : '发布' }}
                  </el-button>
                  <el-button link type="primary" @click="openEdit(row)">编辑</el-button>
                  <el-button link type="danger" @click="remove(row)">删除</el-button>
                </template>
                <el-button v-else link type="primary" @click="openEdit(row)">查看</el-button>
              </template>
            </el-table-column>
          </el-table>

          <div class="table-footer">
            <el-pagination
              v-model:current-page="query.page"
              v-model:page-size="query.pageSize"
              :total="total"
              :page-sizes="PAGE_SIZES"
              layout="total, sizes, prev, pager, next"
              background
              @change="load"
            />
          </div>
        </el-tab-pane>

        <!-- 维护模式 -->
        <el-tab-pane name="maintenance">
          <template #label>
            维护模式
            <el-badge v-if="maintenance?.isActive" is-dot type="danger" class="maint-dot" />
          </template>
          <div v-loading="maintLoading" class="maintenance">
            <el-alert
              v-if="maintenance"
              :type="maintenance.isActive ? 'error' : maintenance.enabled ? 'warning' : 'success'"
              :title="maintStatusTitle"
              :description="maintStatusDesc"
              show-icon
              :closable="false"
              class="maint-status"
            />
            <el-form ref="maintFormRef" :model="maintForm" :rules="maintRules" label-width="110px" :disabled="!auth.canWrite" class="maint-form">
              <el-form-item label="维护开关">
                <el-switch v-model="maintForm.enabled" active-text="开启维护" inactive-text="正常运营" />
              </el-form-item>
              <el-form-item label="维护时间" prop="period">
                <el-date-picker
                  v-model="maintForm.period"
                  type="datetimerange"
                  start-placeholder="开始时间（留空 = 立即）"
                  end-placeholder="结束时间（留空 = 手动结束）"
                  range-separator="至"
                  style="width: 100%; max-width: 460px"
                />
                <div class="text-muted form-tip">
                  开启后，在该时间段内游戏服务器对玩家返回维护中（PROGRESS_MAINTENANCE）。不填时间表示立即开始、直到手动关闭。
                </div>
              </el-form-item>
              <el-form-item label="客户端动作" prop="actionType">
                <el-select v-model="maintForm.actionType" style="width: 260px">
                  <el-option v-for="a in MAINTENANCE_ACTIONS" :key="a.value" :label="a.label" :value="a.value" />
                </el-select>
              </el-form-item>
              <el-form-item label="维护文案" prop="message">
                <LocalizedEditor v-model="maintForm.message" multiline :rows="4" :maxlength="500" placeholder="展示给玩家的维护说明" :disabled="!auth.canWrite" />
                <div class="text-muted form-tip">已填写 {{ filledLangCount(maintForm.message) }} / {{ LANGS.length }} 种语言；未填写的语言由客户端回退显示。</div>
              </el-form-item>
              <el-form-item v-if="auth.canWrite">
                <el-button type="primary" :loading="maintSaving" @click="submitMaintenance">保存维护设置</el-button>
                <el-button @click="loadMaintenance">重置</el-button>
              </el-form-item>
            </el-form>
            <div v-if="maintenance?.updatedAt" class="text-muted">
              最后修改：{{ maintenance.updatedBy }} · {{ formatDateTime(maintenance.updatedAt) }}
            </div>
          </div>
        </el-tab-pane>
      </el-tabs>
    </el-card>

    <!-- 公告编辑 -->
    <el-dialog v-model="dialog.visible" :title="dialogTitle" width="760px" top="6vh" :close-on-click-modal="false">
      <el-form ref="formRef" :model="dialog.form" :rules="rules" label-width="90px" :disabled="!auth.canWrite">
        <el-row :gutter="16">
          <el-col :xs="24" :sm="12">
            <el-form-item label="类型" prop="type">
              <el-radio-group v-model="dialog.form.type">
                <el-radio-button v-for="t in ANNOUNCEMENT_TYPES" :key="t.value" :value="t.value">{{ t.label }}</el-radio-button>
              </el-radio-group>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="置顶权重" prop="priority">
              <el-input-number v-model="dialog.form.priority" :min="0" :max="9999" :precision="0" />
              <span class="text-muted unit">越大越靠前，0 为不置顶</span>
            </el-form-item>
          </el-col>
        </el-row>
        <el-form-item label="展示时间" prop="period">
          <el-date-picker v-model="dialog.startAt" type="datetime" placeholder="开始时间" class="date-half" />
          <span class="range-sep">至</span>
          <el-date-picker v-model="dialog.endAt" type="datetime" placeholder="结束时间（留空 = 长期）" class="date-half" />
        </el-form-item>
        <el-form-item label="标题" prop="title">
          <LocalizedEditor v-model="dialog.form.title" :maxlength="100" placeholder="公告标题" :disabled="!auth.canWrite" />
        </el-form-item>
        <el-form-item label="正文" prop="content">
          <LocalizedEditor v-model="dialog.form.content" multiline :rows="8" :maxlength="5000" placeholder="公告正文" :disabled="!auth.canWrite" />
        </el-form-item>
        <el-form-item label="立即发布">
          <el-switch v-model="dialog.form.isPublished" />
          <span class="text-muted unit">关闭则保存为草稿</span>
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="dialog.visible = false">{{ auth.canWrite ? '取消' : '关闭' }}</el-button>
        <el-button v-if="auth.canWrite" type="primary" :loading="saving" @click="submit">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { ElMessage, ElMessageBox, type FormInstance, type FormRules } from 'element-plus'
import { Plus, Refresh } from '@element-plus/icons-vue'
import LocalizedEditor from '@/components/LocalizedEditor.vue'
import {
  createAnnouncement,
  deleteAnnouncement,
  fetchMaintenance,
  listAnnouncements,
  saveMaintenance,
  setAnnouncementPublished,
  updateAnnouncement,
} from '@/api/announcements'
import type { AnnouncementInput, AnnouncementItem, AnnouncementType, LocalizedText, MaintenanceState } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import {
  ANNOUNCEMENT_TYPES,
  LANGS,
  MAINTENANCE_ACTIONS,
  PAGE_SIZES,
  emptyLocalized,
  filledLangCount,
  pickLocalized,
} from '@/utils/constants'
import { formatDateTime, toIso } from '@/utils/format'

const auth = useAuthStore()
const activeTab = ref('announcements')

// ---------- 公告 ----------
const loading = ref(false)
const saving = ref(false)
const rows = ref<AnnouncementItem[]>([])
const total = ref(0)
const query = reactive({ type: '', published: '', page: 1, pageSize: 20 })

const formRef = ref<FormInstance>()
const dialog = reactive<{
  visible: boolean
  id: number | null
  form: Omit<AnnouncementInput, 'startAt' | 'endAt'>
  startAt: Date | null
  endAt: Date | null
}>({
  visible: false,
  id: null,
  form: { type: 'Notice', title: emptyLocalized(), content: emptyLocalized(), isPublished: false, priority: 0 },
  startAt: null,
  endAt: null,
})

const dialogTitle = computed(() => {
  if (!auth.canWrite) return '查看公告'
  return dialog.id ? '编辑公告' : '新建公告'
})

function localizedRequired(label: string) {
  return {
    validator: (_rule: unknown, value: LocalizedText, callback: (error?: Error) => void) => {
      if (filledLangCount(value) === 0) callback(new Error(`请至少填写一种语言的${label}`))
      else callback()
    },
    trigger: 'change',
  }
}

const rules: FormRules = {
  period: [
    {
      validator: (_rule, _value, callback) => {
        if (!dialog.startAt) callback(new Error('请选择开始时间'))
        else if (dialog.endAt && dialog.endAt.getTime() <= dialog.startAt.getTime()) callback(new Error('结束时间必须晚于开始时间'))
        else callback()
      },
      trigger: 'change',
    },
  ],
  title: [localizedRequired('标题')],
  content: [localizedRequired('正文')],
}

function typeMeta(type: AnnouncementType) {
  return ANNOUNCEMENT_TYPES.find((t) => t.value === type) ?? ANNOUNCEMENT_TYPES[0]
}

function displayStatus(row: AnnouncementItem): { label: string; type: 'success' | 'info' | 'warning'; dark: boolean } {
  if (!row.isPublished) return { label: '草稿', type: 'info', dark: false }
  const now = Date.now()
  if (new Date(row.startAt).getTime() > now) return { label: '待生效', type: 'warning', dark: false }
  if (row.endAt && new Date(row.endAt).getTime() <= now) return { label: '已结束', type: 'info', dark: false }
  return { label: '展示中', type: 'success', dark: true }
}

async function load(): Promise<void> {
  loading.value = true
  try {
    const result = await listAnnouncements({
      page: query.page,
      pageSize: query.pageSize,
      type: query.type || undefined,
      published: query.published || undefined,
    })
    rows.value = result.items
    total.value = result.total
  } catch {
    // 错误提示已由 http 层给出；保留当前列表
  } finally {
    loading.value = false
  }
}

function search(): void {
  query.page = 1
  void load()
}

function openEdit(row?: AnnouncementItem): void {
  dialog.id = row?.id ?? null
  if (row) {
    dialog.form = {
      type: row.type,
      title: { ...row.title },
      content: { ...row.content },
      isPublished: row.isPublished,
      priority: row.priority,
    }
    dialog.startAt = new Date(row.startAt)
    dialog.endAt = row.endAt ? new Date(row.endAt) : null
  } else {
    dialog.form = { type: 'Notice', title: emptyLocalized(), content: emptyLocalized(), isPublished: false, priority: 0 }
    dialog.startAt = new Date()
    dialog.endAt = null
  }
  dialog.visible = true
  formRef.value?.clearValidate()
}

async function submit(): Promise<void> {
  if (!formRef.value) return
  const valid = await formRef.value.validate().catch(() => false)
  if (!valid || !dialog.startAt) return

  const payload: AnnouncementInput = {
    ...dialog.form,
    startAt: dialog.startAt.toISOString(),
    endAt: toIso(dialog.endAt),
  }
  saving.value = true
  try {
    if (dialog.id) await updateAnnouncement(dialog.id, payload)
    else await createAnnouncement(payload)
    ElMessage.success(payload.isPublished ? '公告已保存并发布' : '公告已保存为草稿')
    dialog.visible = false
    await load()
  } catch {
    // 错误提示已由 http 层给出，保留弹窗便于修改
  } finally {
    saving.value = false
  }
}

async function togglePublish(row: AnnouncementItem): Promise<void> {
  const publish = !row.isPublished
  try {
    await ElMessageBox.confirm(
      publish ? `确定发布公告「${pickLocalized(row.title)}」吗？` : `确定撤回公告「${pickLocalized(row.title)}」吗？撤回后玩家将不再看到。`,
      publish ? '发布公告' : '撤回公告',
      { type: 'warning' },
    )
  } catch {
    return // 用户取消
  }
  try {
    await setAnnouncementPublished(row.id, publish)
    ElMessage.success(publish ? '公告已发布' : '公告已撤回')
    await load()
  } catch {
    // 错误提示已由 http 层给出
  }
}

async function remove(row: AnnouncementItem): Promise<void> {
  try {
    await ElMessageBox.confirm(`确定删除公告「${pickLocalized(row.title)}」吗？此操作不可恢复。`, '删除公告', { type: 'warning' })
  } catch {
    return // 用户取消
  }
  try {
    await deleteAnnouncement(row.id)
    ElMessage.success('公告已删除')
    if (rows.value.length === 1 && query.page > 1) query.page--
    await load()
  } catch {
    // 错误提示已由 http 层给出
  }
}

// ---------- 维护模式 ----------
const maintLoading = ref(false)
const maintSaving = ref(false)
const maintenance = ref<MaintenanceState | null>(null)
const maintFormRef = ref<FormInstance>()
const maintForm = reactive<{ enabled: boolean; period: [Date, Date] | null; actionType: number; message: LocalizedText }>({
  enabled: false,
  period: null,
  actionType: 1,
  message: emptyLocalized(),
})

const maintRules: FormRules = {
  period: [
    {
      validator: (_rule, _value, callback) => {
        const p = maintForm.period
        if (p && p[1].getTime() <= p[0].getTime()) callback(new Error('结束时间必须晚于开始时间'))
        else if (maintForm.enabled && p && p[1].getTime() <= Date.now()) callback(new Error('维护结束时间已经过去，请重新选择或清空时间'))
        else callback()
      },
      trigger: 'change',
    },
  ],
  message: [
    {
      validator: (_rule, value: LocalizedText, callback) => {
        if (maintForm.enabled && filledLangCount(value) === 0) callback(new Error('开启维护时请至少填写一种语言的维护文案'))
        else callback()
      },
      trigger: 'change',
    },
  ],
}

const maintStatusTitle = computed(() => {
  const m = maintenance.value
  if (!m) return ''
  if (m.isActive) return '维护中：玩家当前无法进入游戏'
  if (m.enabled) return '已预约维护：尚未到开始时间或已过结束时间'
  return '正常运营中'
})

const maintStatusDesc = computed(() => {
  const m = maintenance.value
  if (!m || !m.enabled) return ''
  return `维护时间：${formatDateTime(m.startAt, '立即')} ~ ${formatDateTime(m.endAt, '手动结束')}`
})

function applyMaintenance(state: MaintenanceState): void {
  maintenance.value = state
  maintForm.enabled = state.enabled
  maintForm.period = state.startAt && state.endAt ? [new Date(state.startAt), new Date(state.endAt)] : null
  maintForm.actionType = state.actionType
  maintForm.message = { ...state.message }
  maintFormRef.value?.clearValidate()
}

async function loadMaintenance(): Promise<void> {
  maintLoading.value = true
  try {
    applyMaintenance(await fetchMaintenance())
  } catch {
    // 错误提示已由 http 层给出
  } finally {
    maintLoading.value = false
  }
}

async function submitMaintenance(): Promise<void> {
  if (!maintFormRef.value) return
  const valid = await maintFormRef.value.validate().catch(() => false)
  if (!valid) return

  const wasEnabled = maintenance.value?.enabled ?? false
  if (maintForm.enabled !== wasEnabled) {
    try {
      await ElMessageBox.confirm(
        maintForm.enabled ? '开启维护后，玩家在维护时间内将无法进入游戏。确认开启？' : '确认关闭维护模式、恢复正常运营？',
        maintForm.enabled ? '开启维护模式' : '关闭维护模式',
        { type: 'warning' },
      )
    } catch {
      return // 用户取消
    }
  }

  maintSaving.value = true
  try {
    const state = await saveMaintenance({
      enabled: maintForm.enabled,
      startAt: maintForm.period ? toIso(maintForm.period[0]) : null,
      endAt: maintForm.period ? toIso(maintForm.period[1]) : null,
      actionType: maintForm.actionType,
      message: maintForm.message,
    })
    applyMaintenance(state)
    ElMessage.success('维护设置已保存')
  } catch {
    // 错误提示已由 http 层给出，保留表单内容
  } finally {
    maintSaving.value = false
  }
}

onMounted(() => {
  void load()
  void loadMaintenance()
})
</script>

<style scoped>
.pin {
  margin-right: 6px;
}

.maint-dot {
  margin-left: 4px;
  vertical-align: 6px;
}

.maintenance {
  max-width: 860px;
}

.maint-status {
  margin-bottom: 20px;
}

.form-tip {
  width: 100%;
  font-size: 12px;
  line-height: 1.6;
  margin-top: 4px;
}

.unit {
  margin-left: 10px;
  font-size: 12px;
}

.date-half {
  flex: 1 1 200px;
}

.range-sep {
  margin: 0 8px;
  color: var(--el-text-color-secondary);
}
</style>
