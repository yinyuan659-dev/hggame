<template>
  <div class="page">
    <el-card shadow="never" class="page-card">
      <el-tabs v-model="activeTab" @tab-change="onTabChange">
        <!-- 发送邮件 -->
        <el-tab-pane label="发送邮件" name="send">
          <el-alert v-if="!auth.canWrite" title="当前账号为只读权限，无法发送邮件" type="info" show-icon :closable="false" class="readonly-tip" />
          <el-form ref="sendFormRef" :model="form" :rules="sendRules" label-width="100px" class="send-form" :disabled="!auth.canWrite">
            <el-form-item label="发送对象" prop="targetType">
              <el-radio-group v-model="form.targetType">
                <el-radio value="Players">指定玩家</el-radio>
                <el-radio value="All">全体玩家（群发）</el-radio>
              </el-radio-group>
              <div v-if="form.targetType === 'All'" class="text-muted form-tip">
                群发会给当前已注册的每个玩家各写入一封邮件；发送之后才注册的玩家不会收到。
              </div>
            </el-form-item>
            <el-form-item v-if="form.targetType === 'Players'" label="玩家 UID" prop="uidText">
              <el-input
                v-model="form.uidText"
                type="textarea"
                :rows="3"
                placeholder="输入玩家 UID（UserUID），多个用逗号、空格或换行分隔（最多 500 个）"
              />
              <div class="text-muted form-tip">已识别 {{ parsedUids.length }} 个 UID</div>
            </el-form-item>
            <el-form-item label="使用模板">
              <el-select v-model="selectedTemplateId" placeholder="选择模板快速填充（可选）" clearable class="template-select" @change="applyTemplate">
                <el-option v-for="t in templates" :key="t.id" :label="t.name" :value="t.id" />
              </el-select>
            </el-form-item>
            <el-form-item label="邮件标题" prop="title">
              <el-input v-model="form.title" maxlength="100" show-word-limit placeholder="请输入邮件标题" />
            </el-form-item>
            <el-form-item label="邮件内容" prop="content">
              <el-input v-model="form.content" type="textarea" :rows="6" maxlength="2000" show-word-limit placeholder="请输入邮件正文" />
            </el-form-item>
            <el-form-item label="有效期" prop="expireDays">
              <el-input-number v-model="form.expireDays" :min="1" :max="365" :precision="0" />
              <span class="unit text-muted">天后过期</span>
            </el-form-item>
            <el-form-item label="附件" prop="attachments">
              <AttachmentEditor v-model="form.attachments" :disabled="!auth.canWrite" />
            </el-form-item>
            <el-form-item>
              <el-button type="primary" :icon="Promotion" :loading="sending" @click="submitSend">发送邮件</el-button>
              <el-button @click="resetSendForm">清空</el-button>
              <el-button :icon="DocumentAdd" @click="saveAsTemplate">存为模板</el-button>
            </el-form-item>
          </el-form>
        </el-tab-pane>

        <!-- 发送记录 -->
        <el-tab-pane label="发送记录" name="records">
          <div class="toolbar">
            <el-input v-model.trim="recordQuery.keyword" placeholder="搜索标题 / 操作人" clearable :prefix-icon="Search" @keyup.enter="searchRecords" @clear="searchRecords" />
            <el-select v-model="recordQuery.targetType" placeholder="全部类型" clearable @change="searchRecords">
              <el-option label="群发" value="All" />
              <el-option label="指定玩家" value="Players" />
            </el-select>
            <el-button type="primary" :icon="Search" @click="searchRecords">查询</el-button>
          </div>
          <el-table v-loading="recordLoading" :data="records" empty-text="暂无邮件发送记录">
            <el-table-column label="发送时间" width="170">
              <template #default="{ row }: { row: GmMailItem }">{{ formatDateTime(row.createdAt) }}</template>
            </el-table-column>
            <el-table-column label="类型" width="100">
              <template #default="{ row }: { row: GmMailItem }">
                <el-tag :type="row.targetType === 'All' ? 'warning' : 'primary'" size="small">
                  {{ row.targetType === 'All' ? '群发' : '指定玩家' }}
                </el-tag>
              </template>
            </el-table-column>
            <el-table-column prop="title" label="标题" min-width="200" show-overflow-tooltip />
            <el-table-column label="附件" min-width="200" show-overflow-tooltip>
              <template #default="{ row }: { row: GmMailItem }">
                <span v-if="row.attachments.length">{{ attachmentSummary(row.attachments) }}</span>
                <span v-else class="text-muted">无</span>
              </template>
            </el-table-column>
            <el-table-column label="送达人数" width="100" align="right">
              <template #default="{ row }: { row: GmMailItem }">{{ formatNumber(row.sentCount) }}</template>
            </el-table-column>
            <el-table-column prop="createdBy" label="操作人" width="120" show-overflow-tooltip />
            <el-table-column label="操作" width="80" fixed="right">
              <template #default="{ row }: { row: GmMailItem }">
                <el-button link type="primary" @click="detail = row">详情</el-button>
              </template>
            </el-table-column>
          </el-table>
          <div class="table-footer">
            <el-pagination
              v-model:current-page="recordQuery.page"
              v-model:page-size="recordQuery.pageSize"
              :total="recordTotal"
              :page-sizes="PAGE_SIZES"
              layout="total, sizes, prev, pager, next"
              background
              @change="loadRecords"
            />
          </div>
        </el-tab-pane>

        <!-- 模板 -->
        <el-tab-pane label="邮件模板" name="templates">
          <div class="toolbar">
            <span class="text-muted">共 {{ templates.length }} 个模板</span>
            <span class="spacer"></span>
            <el-button v-if="auth.canWrite" type="primary" :icon="Plus" @click="openTemplate()">新建模板</el-button>
          </div>
          <el-table v-loading="templateLoading" :data="templates" empty-text="还没有邮件模板">
            <el-table-column prop="name" label="模板名称" min-width="160" show-overflow-tooltip />
            <el-table-column prop="title" label="邮件标题" min-width="180" show-overflow-tooltip />
            <el-table-column label="附件" min-width="200" show-overflow-tooltip>
              <template #default="{ row }: { row: MailTemplateItem }">
                <span v-if="row.attachments.length">{{ attachmentSummary(row.attachments) }}</span>
                <span v-else class="text-muted">无</span>
              </template>
            </el-table-column>
            <el-table-column label="有效期" width="90">
              <template #default="{ row }: { row: MailTemplateItem }">{{ row.expireDays }} 天</template>
            </el-table-column>
            <el-table-column label="更新时间" width="170">
              <template #default="{ row }: { row: MailTemplateItem }">{{ formatDateTime(row.updatedAt) }}</template>
            </el-table-column>
            <el-table-column label="操作" :width="auth.canWrite ? 190 : 80" fixed="right">
              <template #default="{ row }: { row: MailTemplateItem }">
                <el-button link type="primary" @click="useTemplate(row)">使用</el-button>
                <template v-if="auth.canWrite">
                  <el-button link type="primary" @click="openTemplate(row)">编辑</el-button>
                  <el-button link type="danger" @click="removeTemplate(row)">删除</el-button>
                </template>
              </template>
            </el-table-column>
          </el-table>
        </el-tab-pane>
      </el-tabs>
    </el-card>

    <!-- 发送记录详情 -->
    <el-dialog :model-value="!!detail" title="邮件详情" width="640px" @close="detail = null">
      <el-descriptions v-if="detail" :column="1" border size="small">
        <el-descriptions-item label="发送时间">{{ formatDateTime(detail.createdAt) }}</el-descriptions-item>
        <el-descriptions-item label="操作人">{{ detail.createdBy }}</el-descriptions-item>
        <el-descriptions-item label="发送对象">
          <template v-if="detail.targetType === 'All'">全体玩家（送达 {{ formatNumber(detail.sentCount) }} 人）</template>
          <div v-else class="uid-list mono">{{ detail.targetUserUids.join(', ') }}</div>
        </el-descriptions-item>
        <el-descriptions-item label="过期时间">{{ formatDateTime(detail.expireAt) }}</el-descriptions-item>
        <el-descriptions-item label="标题">{{ detail.title }}</el-descriptions-item>
        <el-descriptions-item label="内容"><div class="mail-content">{{ detail.content }}</div></el-descriptions-item>
        <el-descriptions-item label="附件">
          <template v-if="detail.attachments.length">
            <el-tag v-for="(a, i) in detail.attachments" :key="i" class="attachment-tag" type="info">{{ attachmentText(a) }}</el-tag>
          </template>
          <span v-else class="text-muted">无</span>
        </el-descriptions-item>
      </el-descriptions>
    </el-dialog>

    <!-- 模板编辑 -->
    <el-dialog v-model="templateDialog.visible" :title="templateDialog.id ? '编辑模板' : '新建模板'" width="680px" :close-on-click-modal="false">
      <el-form ref="templateFormRef" :model="templateDialog.form" :rules="templateRules" label-width="90px">
        <el-form-item label="模板名称" prop="name">
          <el-input v-model="templateDialog.form.name" maxlength="50" show-word-limit placeholder="例如：维护补偿" />
        </el-form-item>
        <el-form-item label="邮件标题" prop="title">
          <el-input v-model="templateDialog.form.title" maxlength="100" show-word-limit />
        </el-form-item>
        <el-form-item label="邮件内容" prop="content">
          <el-input v-model="templateDialog.form.content" type="textarea" :rows="5" maxlength="2000" show-word-limit />
        </el-form-item>
        <el-form-item label="有效期" prop="expireDays">
          <el-input-number v-model="templateDialog.form.expireDays" :min="1" :max="365" :precision="0" />
          <span class="unit text-muted">天</span>
        </el-form-item>
        <el-form-item label="附件" prop="attachments">
          <AttachmentEditor v-model="templateDialog.form.attachments" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="templateDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="templateSaving" @click="submitTemplate">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { ElMessage, ElMessageBox, type FormInstance, type FormRules } from 'element-plus'
import { DocumentAdd, Plus, Promotion, Search } from '@element-plus/icons-vue'
import AttachmentEditor from '@/components/AttachmentEditor.vue'
import {
  createMailTemplate,
  deleteMailTemplate,
  listMailTemplates,
  listMails,
  sendMail,
  updateMailTemplate,
} from '@/api/mails'
import type { GmMailItem, MailAttachment, MailTargetType, MailTemplateInput, MailTemplateItem } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { PAGE_SIZES, attachmentLabel } from '@/utils/constants'
import { formatDateTime, formatNumber } from '@/utils/format'

/** 与后端 MailController.MaxTargets 一致 */
const MAX_TARGETS = 500

const auth = useAuthStore()
const activeTab = ref('send')

// ---------- 附件通用 ----------
function attachmentText(a: MailAttachment): string {
  const amount = `×${formatNumber(a.amount)}`
  return a.type === 'Item' ? `道具[${a.id}] ${amount}` : `${attachmentLabel(a.type)} ${amount}`
}

function attachmentSummary(list: MailAttachment[]): string {
  return list.map(attachmentText).join('，')
}

/** 返回附件列表的第一个问题，没有问题返回空串 */
function attachmentError(list: MailAttachment[]): string {
  for (const [index, a] of list.entries()) {
    if (a.type === 'Item' && !(a.id > 0)) return `第 ${index + 1} 个附件未填写道具 TID`
    if (!(a.amount > 0)) return `第 ${index + 1} 个附件数量必须大于 0`
  }
  return ''
}

const attachmentRule = {
  validator: (_rule: unknown, value: MailAttachment[], callback: (error?: Error) => void) => {
    const message = attachmentError(value)
    if (message) callback(new Error(message))
    else callback()
  },
  trigger: 'change',
}

// ---------- 模板（发送表单也要用，先声明） ----------
const templateLoading = ref(false)
const templateSaving = ref(false)
const templates = ref<MailTemplateItem[]>([])
const templateFormRef = ref<FormInstance>()
const templateDialog = reactive<{ visible: boolean; id: number | null; form: MailTemplateInput }>({
  visible: false,
  id: null,
  form: { name: '', title: '', content: '', attachments: [], expireDays: 30 },
})

// ---------- 发送 ----------
const sendFormRef = ref<FormInstance>()
const sending = ref(false)
const selectedTemplateId = ref<number>()
const form = reactive({
  targetType: 'Players' as MailTargetType,
  uidText: '',
  title: '',
  content: '',
  expireDays: 30,
  attachments: [] as MailAttachment[],
})

const parsedUids = computed(() => {
  const parts = form.uidText.split(/[\s,，;；]+/).filter(Boolean)
  return [...new Set(parts)]
})

const sendRules: FormRules = {
  uidText: [
    {
      validator: (_rule, _value, callback) => {
        const list = parsedUids.value
        if (list.length === 0) callback(new Error('请至少输入一个玩家 UID'))
        else if (list.some((s) => !/^\d{1,19}$/.test(s))) callback(new Error('UID 只能是数字，请检查输入'))
        else if (list.length > MAX_TARGETS) callback(new Error(`一次最多指定 ${MAX_TARGETS} 个玩家，更多请使用群发`))
        else callback()
      },
      trigger: 'blur',
    },
  ],
  title: [{ required: true, whitespace: true, message: '请输入邮件标题', trigger: 'blur' }],
  content: [{ required: true, whitespace: true, message: '请输入邮件内容', trigger: 'blur' }],
  expireDays: [{ required: true, message: '请输入有效期', trigger: 'blur' }],
  attachments: [attachmentRule],
}

function resetSendForm(): void {
  form.targetType = 'Players'
  form.uidText = ''
  form.title = ''
  form.content = ''
  form.expireDays = 30
  form.attachments = []
  selectedTemplateId.value = undefined
  sendFormRef.value?.clearValidate()
}

function fillFromTemplate(t: MailTemplateItem): void {
  form.title = t.title
  form.content = t.content
  form.expireDays = t.expireDays
  form.attachments = t.attachments.map((a) => ({ ...a }))
  sendFormRef.value?.clearValidate()
}

function applyTemplate(id: number | undefined): void {
  const t = templates.value.find((x) => x.id === id)
  if (t) fillFromTemplate(t)
}

function useTemplate(t: MailTemplateItem): void {
  selectedTemplateId.value = t.id
  fillFromTemplate(t)
  activeTab.value = 'send'
}

async function submitSend(): Promise<void> {
  if (!sendFormRef.value) return
  const valid = await sendFormRef.value.validate().catch(() => false)
  if (!valid) return

  const isAll = form.targetType === 'All'
  const targetText = isAll ? '全体玩家' : `${parsedUids.value.length} 名玩家`
  const attachmentLine = form.attachments.length ? `附件：${attachmentSummary(form.attachments)}` : '无附件'
  try {
    await ElMessageBox.confirm(
      `将向【${targetText}】发送邮件「${form.title.trim()}」。${attachmentLine}。发送后无法撤回，确认发送？`,
      isAll ? '确认群发邮件' : '确认发送邮件',
      { type: 'warning', confirmButtonText: '确认发送' },
    )
  } catch {
    return // 用户取消
  }

  sending.value = true
  try {
    const result = await sendMail({
      targetType: form.targetType,
      userUids: isAll ? [] : parsedUids.value,
      title: form.title.trim(),
      content: form.content.trim(),
      expireDays: form.expireDays,
      attachments: form.attachments,
    })
    ElMessage.success(`邮件已发送，送达 ${formatNumber(result.sentCount)} 名玩家`)
    resetSendForm()
    recordsLoaded = false
  } catch {
    // 错误提示已由 http 层给出，保留表单内容便于修改后重发
  } finally {
    sending.value = false
  }
}

// ---------- 发送记录 ----------
const recordLoading = ref(false)
const records = ref<GmMailItem[]>([])
const recordTotal = ref(0)
const recordQuery = reactive({ keyword: '', targetType: '', page: 1, pageSize: 20 })
const detail = ref<GmMailItem | null>(null)
let recordsLoaded = false

async function loadRecords(): Promise<void> {
  recordLoading.value = true
  try {
    const result = await listMails({
      ...recordQuery,
      keyword: recordQuery.keyword || undefined,
      targetType: recordQuery.targetType || undefined,
    })
    records.value = result.items
    recordTotal.value = result.total
    recordsLoaded = true
  } catch {
    // 错误提示已由 http 层给出；保留当前列表
  } finally {
    recordLoading.value = false
  }
}

function searchRecords(): void {
  recordQuery.page = 1
  void loadRecords()
}

function onTabChange(name: string | number): void {
  if (name === 'records' && !recordsLoaded) void loadRecords()
}

// ---------- 模板管理 ----------
const templateRules: FormRules = {
  name: [{ required: true, whitespace: true, message: '请输入模板名称', trigger: 'blur' }],
  title: [{ required: true, whitespace: true, message: '请输入邮件标题', trigger: 'blur' }],
  content: [{ required: true, whitespace: true, message: '请输入邮件内容', trigger: 'blur' }],
  attachments: [attachmentRule],
}

async function loadTemplates(): Promise<void> {
  templateLoading.value = true
  try {
    templates.value = await listMailTemplates()
  } catch {
    // 错误提示已由 http 层给出
  } finally {
    templateLoading.value = false
  }
}

function openTemplate(row?: MailTemplateItem, preset?: MailTemplateInput): void {
  templateDialog.id = row?.id ?? null
  templateDialog.form = row
    ? { name: row.name, title: row.title, content: row.content, expireDays: row.expireDays, attachments: row.attachments.map((a) => ({ ...a })) }
    : (preset ?? { name: '', title: '', content: '', attachments: [], expireDays: 30 })
  templateDialog.visible = true
  templateFormRef.value?.clearValidate()
}

function saveAsTemplate(): void {
  openTemplate(undefined, {
    name: '',
    title: form.title,
    content: form.content,
    expireDays: form.expireDays,
    attachments: form.attachments.map((a) => ({ ...a })),
  })
}

async function submitTemplate(): Promise<void> {
  if (!templateFormRef.value) return
  const valid = await templateFormRef.value.validate().catch(() => false)
  if (!valid) return

  templateSaving.value = true
  try {
    const payload: MailTemplateInput = {
      ...templateDialog.form,
      name: templateDialog.form.name.trim(),
      title: templateDialog.form.title.trim(),
      content: templateDialog.form.content.trim(),
    }
    if (templateDialog.id) await updateMailTemplate(templateDialog.id, payload)
    else await createMailTemplate(payload)
    ElMessage.success('模板已保存')
    templateDialog.visible = false
    await loadTemplates()
  } catch {
    // 错误提示已由 http 层给出，保留弹窗便于修改
  } finally {
    templateSaving.value = false
  }
}

async function removeTemplate(row: MailTemplateItem): Promise<void> {
  try {
    await ElMessageBox.confirm(`确定删除模板「${row.name}」吗？`, '删除模板', { type: 'warning' })
  } catch {
    return // 用户取消
  }
  try {
    await deleteMailTemplate(row.id)
    ElMessage.success('模板已删除')
    if (selectedTemplateId.value === row.id) selectedTemplateId.value = undefined
    await loadTemplates()
  } catch {
    // 错误提示已由 http 层给出
  }
}

onMounted(loadTemplates)
</script>

<style scoped>
.send-form {
  max-width: 820px;
}

.template-select {
  width: 320px;
  max-width: 100%;
}

.unit {
  margin-left: 10px;
}

.form-tip {
  width: 100%;
  font-size: 12px;
  line-height: 1.6;
}

.uid-list {
  max-height: 120px;
  overflow: auto;
  word-break: break-all;
}

.mail-content {
  white-space: pre-wrap;
  word-break: break-word;
}

.attachment-tag {
  margin: 0 6px 6px 0;
}
</style>
