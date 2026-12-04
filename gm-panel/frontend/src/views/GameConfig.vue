<template>
  <div class="page">
    <el-card shadow="never" class="page-card">
      <el-tabs v-model="activeTab" @tab-change="onTabChange">
        <!-- 游戏常量 -->
        <el-tab-pane :label="`游戏常量（${constants.length}）`" name="constants">
          <div class="toolbar">
            <el-input v-model.trim="constKeyword" placeholder="搜索常量键 / 说明" clearable :prefix-icon="Search" />
            <el-checkbox v-model="onlyEmpty">只看未配置（全为 0）</el-checkbox>
            <span class="spacer"></span>
            <span class="text-muted">键为 TGameConstType 枚举；初始值为 0，导入 TGameConst 数值表后自动填入真实数值</span>
          </div>
          <el-table v-loading="constLoading" :data="filteredConstants" max-height="640" empty-text="没有匹配的常量">
            <el-table-column prop="key" label="常量键（GameConst）" min-width="300" class-name="mono" show-overflow-tooltip />
            <el-table-column prop="value1" label="Value1" min-width="110" show-overflow-tooltip />
            <el-table-column prop="value2" label="Value2" min-width="110" show-overflow-tooltip />
            <el-table-column prop="value3" label="Value3" min-width="110" show-overflow-tooltip />
            <el-table-column prop="description" label="说明" min-width="200" show-overflow-tooltip />
            <el-table-column label="最后修改" width="230">
              <template #default="{ row }: { row: GameConstItem }">
                <span v-if="row.updatedAt">{{ row.updatedBy }} · {{ formatDateTime(row.updatedAt) }}</span>
                <span v-else class="text-muted">未修改</span>
              </template>
            </el-table-column>
            <el-table-column v-if="auth.canWrite" label="操作" width="80" fixed="right">
              <template #default="{ row }: { row: GameConstItem }">
                <el-button link type="primary" @click="openConst(row)">修改</el-button>
              </template>
            </el-table-column>
          </el-table>
        </el-tab-pane>

        <!-- 数值表 -->
        <el-tab-pane :label="`数值表（${tables.length}）`" name="tables">
          <div class="tables-layout">
            <div class="table-list">
              <el-input v-model.trim="tableKeyword" placeholder="搜索表名" clearable :prefix-icon="Search" />
              <el-radio-group v-model="tableKind" size="small" class="kind-filter">
                <el-radio-button value="all">全部</el-radio-button>
                <el-radio-button value="data">数值表</el-radio-button>
                <el-radio-button value="string">文本表</el-radio-button>
                <el-radio-button value="filled">有数据</el-radio-button>
              </el-radio-group>
              <el-scrollbar v-loading="tablesLoading" class="table-scroll">
                <div
                  v-for="t in filteredTables"
                  :key="t.name"
                  class="table-entry"
                  :class="{ active: t.name === selectedName }"
                  @click="selectTable(t.name)"
                >
                  <span class="entry-name mono" :title="t.name">{{ t.name }}</span>
                  <span class="entry-meta">
                    <el-tag v-if="t.rowCount > 0" size="small" type="success">{{ formatNumber(t.rowCount) }} 行</el-tag>
                    <span v-else class="text-muted">{{ t.columnCount }} 列</span>
                  </span>
                </div>
                <el-empty v-if="!tablesLoading && filteredTables.length === 0" description="没有匹配的表" :image-size="60" />
              </el-scrollbar>
              <div class="text-muted list-footer">显示 {{ filteredTables.length }} / {{ tables.length }} 张表</div>
            </div>

            <div class="table-detail">
              <el-empty v-if="!schema" description="请在左侧选择一张数值表" />
              <template v-else>
                <div class="toolbar">
                  <span class="table-name mono">{{ schema.name }}</span>
                  <el-tag size="small" type="info">{{ schema.columns.length }} 列</el-tag>
                  <el-tag size="small" :type="schema.rowCount > 0 ? 'success' : 'info'">{{ formatNumber(schema.rowCount) }} 行</el-tag>
                  <span class="spacer"></span>
                  <el-input v-model.trim="rowQuery.keyword" placeholder="搜索行内容" clearable :prefix-icon="Search" class="row-search" @keyup.enter="searchRows" @clear="searchRows" />
                  <template v-if="auth.canWrite">
                    <el-button type="primary" :icon="Upload" @click="openImport">导入 JSON</el-button>
                    <el-button v-if="schema.rowCount > 0" type="danger" plain :icon="Delete" @click="clearRows">清空</el-button>
                  </template>
                </div>

                <el-collapse class="columns-collapse">
                  <el-collapse-item :title="`列定义（${schema.columns.length}）`" name="columns">
                    <el-tag v-for="col in schema.columns" :key="col" size="small" type="info" class="column-tag mono">{{ col }}</el-tag>
                  </el-collapse-item>
                </el-collapse>

                <el-alert
                  v-if="schema.rowCount === 0"
                  type="info"
                  show-icon
                  :closable="false"
                  title="这张表还没有导入数据"
                  description="当前只有从客户端元数据还原的列定义。把 CDN tabledata 解包得到的该表 JSON 数组导入后，即可在这里查看具体数值。"
                  class="empty-tip"
                />
                <template v-else>
                  <el-table v-loading="rowsLoading" :data="rows" size="small" border max-height="560" empty-text="没有匹配的行">
                    <el-table-column
                      v-for="col in schema.columns"
                      :key="col"
                      :label="col"
                      :min-width="columnWidth(col)"
                      show-overflow-tooltip
                    >
                      <template #default="{ row }: { row: GameTableRow }">{{ cellText(row.data[col]) }}</template>
                    </el-table-column>
                  </el-table>
                  <div class="table-footer">
                    <el-pagination
                      v-model:current-page="rowQuery.page"
                      v-model:page-size="rowQuery.pageSize"
                      :total="rowTotal"
                      :page-sizes="PAGE_SIZES"
                      layout="total, sizes, prev, pager, next, jumper"
                      background
                      size="small"
                      @change="loadRows"
                    />
                  </div>
                </template>
              </template>
            </div>
          </div>
        </el-tab-pane>
      </el-tabs>
    </el-card>

    <!-- 修改常量 -->
    <el-dialog v-model="constDialog.visible" title="修改游戏常量" width="520px" :close-on-click-modal="false">
      <el-form label-width="90px" @submit.prevent>
        <el-form-item label="常量键"><span class="mono">{{ constDialog.key }}</span></el-form-item>
        <el-form-item v-for="field in CONST_VALUE_FIELDS" :key="field" :label="CONST_VALUE_LABELS[field]">
          <el-input-number
            v-model="constDialog[field]"
            :min="0"
            :max="CONST_VALUE_MAX"
            :precision="0"
            :controls="false"
            :value-on-clear="0"
            style="width: 100%"
          />
        </el-form-item>
        <el-form-item label="说明"><el-input v-model="constDialog.description" maxlength="200" show-word-limit placeholder="给运营同事看的备注（可选）" /></el-form-item>
      </el-form>
      <el-alert type="warning" show-icon :closable="false" title="修改会直接写入共享数据库，游戏服务器重新加载常量后生效。" />
      <template #footer>
        <el-button @click="constDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="constSaving" @click="submitConst">保存</el-button>
      </template>
    </el-dialog>

    <!-- 导入表数据 -->
    <el-dialog v-model="importDialog.visible" :title="`导入数据：${schema?.name ?? ''}`" width="640px" :close-on-click-modal="false">
      <el-alert type="warning" show-icon :closable="false" class="import-tip" title="导入会整表覆盖该表已有的数据" description="文件内容必须是 JSON 数组，每个元素是一行（对象），键名对应列名。" />
      <el-upload drag :auto-upload="false" :show-file-list="false" accept=".json,application/json" :on-change="onImportFile">
        <el-icon class="el-icon--upload"><UploadFilled /></el-icon>
        <div class="el-upload__text">把 JSON 文件拖到这里，或<em>点击选择</em></div>
      </el-upload>
      <div v-if="importDialog.fileName" class="import-summary">
        <template v-if="importDialog.error">
          <span class="text-danger">{{ importDialog.fileName }}：{{ importDialog.error }}</span>
        </template>
        <template v-else>
          <span class="text-success">{{ importDialog.fileName }}：解析成功，共 {{ formatNumber(importDialog.rows.length) }} 行</span>
          <div v-if="importDialog.unknownColumns.length" class="text-muted">
            其中有 {{ importDialog.unknownColumns.length }} 个键不在列定义中（仍会保存）：{{ importDialog.unknownColumns.slice(0, 8).join('、') }}{{ importDialog.unknownColumns.length > 8 ? ' …' : '' }}
          </div>
        </template>
      </div>
      <template #footer>
        <el-button @click="importDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="importDialog.saving" :disabled="importDialog.rows.length === 0 || !!importDialog.error" @click="submitImport">
          覆盖导入
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { ElMessage, ElMessageBox, type UploadFile } from 'element-plus'
import { Delete, Search, Upload, UploadFilled } from '@element-plus/icons-vue'
import {
  clearTableRows,
  fetchTable,
  importTableRows,
  listConstants,
  listTableRows,
  listTables,
  updateConstant,
} from '@/api/gameConfig'
import type { GameConstItem, GameTableInfo, GameTableRow, GameTableSchema } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { PAGE_SIZES } from '@/utils/constants'
import { formatDateTime, formatNumber } from '@/utils/format'

/** 单次导入的文件大小上限（与后端请求体限制保持在同一量级） */
const MAX_IMPORT_BYTES = 20 * 1024 * 1024

const auth = useAuthStore()
const activeTab = ref('constants')

// ---------- 游戏常量 ----------
const constLoading = ref(false)
const constSaving = ref(false)
const constants = ref<GameConstItem[]>([])
const constKeyword = ref('')
const onlyEmpty = ref(false)
const constDialog = reactive({ visible: false, key: '', value1: 0, value2: 0, value3: 0, description: '' })

/** 客户端 TGameConst 的 Value1/2/3 是 uint */
const CONST_VALUE_MAX = 4294967295
const CONST_VALUE_FIELDS = ['value1', 'value2', 'value3'] as const
const CONST_VALUE_LABELS: Record<(typeof CONST_VALUE_FIELDS)[number], string> = {
  value1: 'Value1',
  value2: 'Value2',
  value3: 'Value3',
}

const filteredConstants = computed(() => {
  const keyword = constKeyword.value.toLowerCase()
  return constants.value.filter((c) => {
    // “未配置” = 三个值都还是 0（数值表没导入、也没人改过）
    if (onlyEmpty.value && (c.value1 !== 0 || c.value2 !== 0 || c.value3 !== 0)) return false
    if (!keyword) return true
    return c.key.toLowerCase().includes(keyword) || c.description.toLowerCase().includes(keyword)
  })
})

async function loadConstants(): Promise<void> {
  constLoading.value = true
  try {
    constants.value = await listConstants()
  } catch {
    // 错误提示已由 http 层给出
  } finally {
    constLoading.value = false
  }
}

function openConst(row: GameConstItem): void {
  Object.assign(constDialog, {
    visible: true,
    key: row.key,
    value1: row.value1,
    value2: row.value2,
    value3: row.value3,
    description: row.description,
  })
}

async function submitConst(): Promise<void> {
  constSaving.value = true
  try {
    const updated = await updateConstant(constDialog.key, {
      value1: constDialog.value1,
      value2: constDialog.value2,
      value3: constDialog.value3,
      description: constDialog.description.trim(),
    })
    const index = constants.value.findIndex((c) => c.key === updated.key)
    if (index >= 0) constants.value[index] = updated
    ElMessage.success(`常量 ${updated.key} 已保存`)
    constDialog.visible = false
  } catch {
    // 错误提示已由 http 层给出，保留弹窗便于修改
  } finally {
    constSaving.value = false
  }
}

// ---------- 数值表 ----------
const tablesLoading = ref(false)
const tables = ref<GameTableInfo[]>([])
const tableKeyword = ref('')
const tableKind = ref<'all' | 'data' | 'string' | 'filled'>('all')
const selectedName = ref('')
const schema = ref<GameTableSchema | null>(null)
const rowsLoading = ref(false)
const rows = ref<GameTableRow[]>([])
const rowTotal = ref(0)
const rowQuery = reactive({ keyword: '', page: 1, pageSize: 20 })
let tablesLoaded = false

const filteredTables = computed(() => {
  const keyword = tableKeyword.value.toLowerCase()
  return tables.value.filter((t) => {
    if (tableKind.value === 'data' && t.isStringTable) return false
    if (tableKind.value === 'string' && !t.isStringTable) return false
    if (tableKind.value === 'filled' && t.rowCount === 0) return false
    return !keyword || t.name.toLowerCase().includes(keyword)
  })
})

async function loadTables(): Promise<void> {
  tablesLoading.value = true
  try {
    tables.value = await listTables()
    tablesLoaded = true
  } catch {
    // 错误提示已由 http 层给出
  } finally {
    tablesLoading.value = false
  }
}

async function selectTable(name: string): Promise<void> {
  selectedName.value = name
  rowQuery.keyword = ''
  rowQuery.page = 1
  rows.value = []
  rowTotal.value = 0
  try {
    const result = await fetchTable(name)
    if (selectedName.value !== name) return // 期间用户已切到别的表
    schema.value = result
    if (result.rowCount > 0) await loadRows()
  } catch {
    // 错误提示已由 http 层给出
    if (selectedName.value === name) schema.value = null
  }
}

async function loadRows(): Promise<void> {
  const name = selectedName.value
  if (!name) return
  rowsLoading.value = true
  try {
    const result = await listTableRows(name, { ...rowQuery, keyword: rowQuery.keyword || undefined })
    if (selectedName.value !== name) return
    rows.value = result.items
    rowTotal.value = result.total
  } catch {
    // 错误提示已由 http 层给出；保留当前数据
  } finally {
    rowsLoading.value = false
  }
}

function searchRows(): void {
  rowQuery.page = 1
  void loadRows()
}

function columnWidth(column: string): number {
  return Math.min(260, Math.max(90, column.length * 9 + 24))
}

function cellText(value: unknown): string {
  if (value === null || value === undefined) return ''
  if (typeof value === 'object') return JSON.stringify(value)
  return String(value)
}

function onTabChange(name: string | number): void {
  if (name === 'tables' && !tablesLoaded) void loadTables()
}

// ---------- 导入 / 清空 ----------
const importDialog = reactive<{
  visible: boolean
  saving: boolean
  fileName: string
  error: string
  rows: Record<string, unknown>[]
  unknownColumns: string[]
}>({ visible: false, saving: false, fileName: '', error: '', rows: [], unknownColumns: [] })

function openImport(): void {
  Object.assign(importDialog, { visible: true, saving: false, fileName: '', error: '', rows: [], unknownColumns: [] })
}

async function onImportFile(file: UploadFile): Promise<void> {
  importDialog.fileName = file.name
  importDialog.error = ''
  importDialog.rows = []
  importDialog.unknownColumns = []

  const raw = file.raw
  if (!raw) {
    importDialog.error = '无法读取文件'
    return
  }
  if (raw.size > MAX_IMPORT_BYTES) {
    importDialog.error = `文件过大（上限 ${MAX_IMPORT_BYTES / 1024 / 1024} MB）`
    return
  }

  let content: string
  try {
    content = await raw.text()
  } catch (error) {
    importDialog.error = `读取文件失败：${error instanceof Error ? error.message : String(error)}`
    return
  }

  let parsed: unknown
  try {
    parsed = JSON.parse(content)
  } catch (error) {
    importDialog.error = `不是合法的 JSON：${error instanceof Error ? error.message : String(error)}`
    return
  }
  if (!Array.isArray(parsed)) {
    importDialog.error = '内容必须是 JSON 数组'
    return
  }
  if (parsed.length === 0) {
    importDialog.error = '数组为空，没有可导入的行'
    return
  }
  const badIndex = parsed.findIndex((r) => r === null || typeof r !== 'object' || Array.isArray(r))
  if (badIndex >= 0) {
    importDialog.error = `第 ${badIndex + 1} 个元素不是对象`
    return
  }

  const known = new Set(schema.value?.columns ?? [])
  const unknown = new Set<string>()
  for (const row of parsed as Record<string, unknown>[]) {
    for (const key of Object.keys(row)) {
      if (!known.has(key)) unknown.add(key)
    }
  }
  importDialog.rows = parsed as Record<string, unknown>[]
  importDialog.unknownColumns = [...unknown]
}

async function submitImport(): Promise<void> {
  const name = schema.value?.name
  if (!name) return
  importDialog.saving = true
  try {
    const result = await importTableRows(name, importDialog.rows)
    const extra = result.constantsUpdated > 0 ? `，并同步更新了 ${result.constantsUpdated} 项游戏常量` : ''
    ElMessage.success(`已导入 ${formatNumber(result.imported)} 行${extra}`)
    importDialog.visible = false
    await Promise.all([loadTables(), selectTable(name)])
    if (result.constantsUpdated > 0) await loadConstants()
  } catch {
    // 错误提示已由 http 层给出，保留弹窗便于更换文件
  } finally {
    importDialog.saving = false
  }
}

async function clearRows(): Promise<void> {
  const name = schema.value?.name
  if (!name) return
  try {
    await ElMessageBox.confirm(`确定清空表 ${name} 已导入的全部数据吗？列定义不受影响。`, '清空表数据', { type: 'warning' })
  } catch {
    return // 用户取消
  }
  try {
    await clearTableRows(name)
    ElMessage.success('表数据已清空')
    await Promise.all([loadTables(), selectTable(name)])
  } catch {
    // 错误提示已由 http 层给出
  }
}

onMounted(loadConstants)
</script>

<style scoped>
.tables-layout {
  display: flex;
  gap: 16px;
  align-items: flex-start;
}

.table-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
  width: 300px;
  flex-shrink: 0;
}

.kind-filter {
  display: flex;
}

.kind-filter :deep(.el-radio-button) {
  flex: 1;
}

.kind-filter :deep(.el-radio-button__inner) {
  width: 100%;
  padding-left: 0;
  padding-right: 0;
}

.table-scroll {
  height: 600px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
}

.table-entry {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 8px 12px;
  cursor: pointer;
  border-bottom: 1px solid var(--el-border-color-lighter);
  font-size: 13px;
}

.table-entry:hover {
  background: var(--el-fill-color-light);
}

.table-entry.active {
  background: var(--el-color-primary-light-9);
  color: var(--el-color-primary-dark-2);
}

.entry-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.entry-meta {
  flex-shrink: 0;
  font-size: 12px;
}

.list-footer {
  font-size: 12px;
}

.table-detail {
  flex: 1;
  min-width: 0;
}

.table-name {
  font-size: 16px;
  font-weight: 600;
}

.toolbar .row-search {
  width: 200px;
}

.columns-collapse {
  margin-bottom: 12px;
}

.column-tag {
  margin: 0 6px 6px 0;
}

.empty-tip,
.import-tip {
  margin-bottom: 12px;
}

.import-summary {
  margin-top: 12px;
  font-size: 13px;
  line-height: 1.7;
  word-break: break-all;
}

@media (max-width: 992px) {
  .tables-layout {
    flex-direction: column;
  }

  .table-list {
    width: 100%;
  }

  .table-scroll {
    height: 240px;
  }

  .table-detail {
    width: 100%;
  }
}
</style>
