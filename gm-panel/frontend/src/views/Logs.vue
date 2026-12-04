<template>
  <div class="page">
    <el-card shadow="never" class="page-card">
      <el-tabs v-model="activeTab" @tab-change="onTabChange">
        <!-- GM 操作日志 -->
        <el-tab-pane label="GM 操作日志" name="operations">
          <div class="toolbar">
            <el-select v-model="opQuery.module" placeholder="全部模块" clearable @change="searchOps">
              <el-option v-for="m in meta.modules" :key="m" :label="moduleLabel(m)" :value="m" />
            </el-select>
            <el-input v-model.trim="opQuery.gmUsername" placeholder="操作人账号" clearable @keyup.enter="searchOps" @clear="searchOps" />
            <el-input v-model.trim="opQuery.keyword" placeholder="搜索操作内容 / 目标 ID" clearable :prefix-icon="Search" @keyup.enter="searchOps" @clear="searchOps" />
            <el-date-picker
              v-model="opRange"
              type="datetimerange"
              start-placeholder="开始时间"
              end-placeholder="结束时间"
              range-separator="至"
              :shortcuts="RANGE_SHORTCUTS"
              @change="searchOps"
            />
            <el-button type="primary" :icon="Search" @click="searchOps">查询</el-button>
          </div>
          <el-table v-loading="opLoading" :data="opRows" empty-text="没有符合条件的操作日志">
            <el-table-column type="expand">
              <template #default="{ row }: { row: OperationLogItem }">
                <div class="log-detail">
                  <div class="text-muted">
                    动作：{{ row.action }}
                    <template v-if="row.targetType"> · 目标：{{ row.targetType }} {{ row.targetId }}</template>
                  </div>
                  <pre v-if="row.detail" class="json-block">{{ prettyJson(row.detail) }}</pre>
                  <div v-else class="text-muted">无附加详情</div>
                </div>
              </template>
            </el-table-column>
            <el-table-column label="时间" width="170">
              <template #default="{ row }: { row: OperationLogItem }">{{ formatDateTime(row.createdAt) }}</template>
            </el-table-column>
            <el-table-column prop="gmUsername" label="操作人" width="130" show-overflow-tooltip />
            <el-table-column label="模块" width="110">
              <template #default="{ row }: { row: OperationLogItem }">
                <el-tag size="small" type="info">{{ moduleLabel(row.module) }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column prop="summary" label="操作内容" min-width="300" show-overflow-tooltip />
            <el-table-column label="目标" min-width="170" show-overflow-tooltip>
              <template #default="{ row }: { row: OperationLogItem }">
                <router-link v-if="row.targetType === 'Player' && row.targetId" :to="`/players/${row.targetId}`" class="mono">
                  {{ row.targetId }}
                </router-link>
                <span v-else-if="row.targetId" class="mono">{{ row.targetId }}</span>
                <span v-else class="text-muted">-</span>
              </template>
            </el-table-column>
            <el-table-column prop="ip" label="IP" width="140" show-overflow-tooltip />
          </el-table>
          <div class="table-footer">
            <el-pagination
              v-model:current-page="opQuery.page"
              v-model:page-size="opQuery.pageSize"
              :total="opTotal"
              :page-sizes="PAGE_SIZES"
              layout="total, sizes, prev, pager, next, jumper"
              background
              @change="loadOps"
            />
          </div>
        </el-tab-pane>

        <!-- 游戏行为日志 -->
        <el-tab-pane label="游戏行为日志" name="game">
          <div class="toolbar">
            <el-input v-model.trim="gameQuery.userUid" placeholder="玩家 UID" clearable @keyup.enter="searchGame" @clear="searchGame" />
            <el-select v-model="gameQuery.logType" placeholder="全部类型" clearable filterable @change="searchGame">
              <el-option v-for="t in meta.gameLogTypes" :key="t" :label="gameLogTypeLabel(t)" :value="t" />
            </el-select>
            <el-date-picker
              v-model="gameRange"
              type="datetimerange"
              start-placeholder="开始时间"
              end-placeholder="结束时间"
              range-separator="至"
              :shortcuts="RANGE_SHORTCUTS"
              @change="searchGame"
            />
            <el-button type="primary" :icon="Search" @click="searchGame">查询</el-button>
          </div>
          <el-alert
            v-if="gameLoaded && gameTotal === 0 && !gameFiltered"
            type="info"
            show-icon
            :closable="false"
            class="empty-tip"
            title="还没有游戏行为日志"
            description="这里展示游戏服务器写入 game_log 表的登录、登出、交易等记录；游戏服尚未写入时为空。抽卡记录直接取自游戏表，请看「抽卡记录」标签。"
          />
          <el-table v-loading="gameLoading" :data="gameRows" empty-text="没有符合条件的游戏日志">
            <el-table-column type="expand">
              <template #default="{ row }: { row: GameLogItem }">
                <div class="log-detail">
                  <pre v-if="row.detail" class="json-block">{{ prettyJson(row.detail) }}</pre>
                  <div v-else class="text-muted">无附加详情</div>
                </div>
              </template>
            </el-table-column>
            <el-table-column label="时间" width="170">
              <template #default="{ row }: { row: GameLogItem }">{{ formatDateTime(row.createdAt) }}</template>
            </el-table-column>
            <el-table-column label="类型" width="110">
              <template #default="{ row }: { row: GameLogItem }">
                <el-tag size="small" :type="LOG_TAG[row.logType] ?? 'info'">{{ gameLogTypeLabel(row.logType) }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column label="玩家" min-width="260">
              <template #default="{ row }: { row: GameLogItem }">
                <router-link :to="`/players/${row.userUid}`" class="mono">{{ row.userUid }}</router-link>
                <span v-if="row.userName" class="player-name">{{ row.userName }}</span>
              </template>
            </el-table-column>
            <el-table-column prop="detail" label="详情" min-width="300" show-overflow-tooltip />
            <el-table-column prop="ip" label="IP" width="140" show-overflow-tooltip />
          </el-table>
          <div class="table-footer">
            <el-pagination
              v-model:current-page="gameQuery.page"
              v-model:page-size="gameQuery.pageSize"
              :total="gameTotal"
              :page-sizes="PAGE_SIZES"
              layout="total, sizes, prev, pager, next, jumper"
              background
              @change="loadGame"
            />
          </div>
        </el-tab-pane>

        <!-- 抽卡记录 -->
        <el-tab-pane label="抽卡记录" name="gacha">
          <div class="toolbar">
            <el-input v-model.trim="gachaQuery.userUid" placeholder="玩家 UID" clearable @keyup.enter="searchGacha" @clear="searchGacha" />
            <el-input-number v-model="gachaQuery.gachaTid" :min="1" :precision="0" :controls="false" placeholder="卡池 TID" class="tid-input" @change="searchGacha" />
            <el-date-picker
              v-model="gachaRange"
              type="datetimerange"
              start-placeholder="开始时间"
              end-placeholder="结束时间"
              range-separator="至"
              :shortcuts="RANGE_SHORTCUTS"
              @change="searchGacha"
            />
            <el-button type="primary" :icon="Search" @click="searchGacha">查询</el-button>
          </div>
          <el-table v-loading="gachaLoading" :data="gachaRows" empty-text="没有符合条件的抽卡记录">
            <el-table-column label="时间" width="170">
              <template #default="{ row }: { row: GachaLogItem }">{{ formatDateTime(row.createdAt) }}</template>
            </el-table-column>
            <el-table-column label="玩家" min-width="260">
              <template #default="{ row }: { row: GachaLogItem }">
                <router-link :to="`/players/${row.userUid}`" class="mono">{{ row.userUid }}</router-link>
                <span v-if="row.userName" class="player-name">{{ row.userName }}</span>
              </template>
            </el-table-column>
            <el-table-column prop="gachaTid" label="卡池 TID" width="110" />
            <el-table-column prop="rewardTid" label="获得 TID" min-width="110" />
            <el-table-column label="品质" width="150">
              <template #default="{ row }: { row: GachaLogItem }">
                <el-rate v-if="row.rewardQuality >= 1 && row.rewardQuality <= 5" :model-value="row.rewardQuality" :max="5" disabled size="small" />
                <span v-else>{{ row.rewardQuality }}</span>
              </template>
            </el-table-column>
            <el-table-column prop="pityCount" label="保底计数" width="100" align="right" />
          </el-table>
          <div class="table-footer">
            <el-pagination
              v-model:current-page="gachaQuery.page"
              v-model:page-size="gachaQuery.pageSize"
              :total="gachaTotal"
              :page-sizes="PAGE_SIZES"
              layout="total, sizes, prev, pager, next, jumper"
              background
              @change="loadGacha"
            />
          </div>
        </el-tab-pane>
      </el-tabs>
    </el-card>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import dayjs from 'dayjs'
import { ElMessage } from 'element-plus'
import { Search } from '@element-plus/icons-vue'
import { fetchLogMeta, listGachaLogs, listGameLogs, listOperationLogs } from '@/api/logs'
import type { GachaLogItem, GameLogItem, LogMeta, OperationLogItem } from '@/api/types'
import { PAGE_SIZES, gameLogTypeLabel, moduleLabel } from '@/utils/constants'
import { formatDateTime, prettyJson, toIso } from '@/utils/format'

type Range = [Date, Date] | null

const RANGE_SHORTCUTS = [
  { text: '今天', value: (): [Date, Date] => [dayjs().startOf('day').toDate(), dayjs().endOf('day').toDate()] },
  { text: '最近24小时', value: (): [Date, Date] => [dayjs().subtract(1, 'day').toDate(), new Date()] },
  { text: '最近7天', value: (): [Date, Date] => [dayjs().subtract(7, 'day').startOf('day').toDate(), new Date()] },
  { text: '最近30天', value: (): [Date, Date] => [dayjs().subtract(30, 'day').startOf('day').toDate(), new Date()] },
]

const LOG_TAG: Record<string, 'primary' | 'success' | 'warning' | 'danger' | 'info'> = {
  REGISTER: 'success',
  LOGIN: 'primary',
  LOGOUT: 'info',
  GACHA: 'warning',
  SHOP: 'danger',
}

const UID_PATTERN = /^\d{1,19}$/

const activeTab = ref('operations')
const meta = ref<LogMeta>({ modules: [], gameLogTypes: [] })

function rangeParams(range: Range): { from?: string; to?: string } {
  return { from: toIso(range?.[0]) ?? undefined, to: toIso(range?.[1]) ?? undefined }
}

/** UID 输入不合法时提示并返回 false */
function checkUid(uid: string): boolean {
  if (uid && !UID_PATTERN.test(uid)) {
    ElMessage.warning('玩家 UID 只能是数字')
    return false
  }
  return true
}

// ---------- GM 操作日志 ----------
const opLoading = ref(false)
const opRows = ref<OperationLogItem[]>([])
const opTotal = ref(0)
const opRange = ref<Range>(null)
const opQuery = reactive({ module: '', gmUsername: '', keyword: '', page: 1, pageSize: 20 })

async function loadOps(): Promise<void> {
  opLoading.value = true
  try {
    const result = await listOperationLogs({
      page: opQuery.page,
      pageSize: opQuery.pageSize,
      module: opQuery.module || undefined,
      gmUsername: opQuery.gmUsername || undefined,
      keyword: opQuery.keyword || undefined,
      ...rangeParams(opRange.value),
    })
    opRows.value = result.items
    opTotal.value = result.total
  } catch {
    // 错误提示已由 http 层给出；保留当前列表
  } finally {
    opLoading.value = false
  }
}

function searchOps(): void {
  opQuery.page = 1
  void loadOps()
}

// ---------- 游戏行为日志 ----------
const gameLoading = ref(false)
const gameLoaded = ref(false)
const gameRows = ref<GameLogItem[]>([])
const gameTotal = ref(0)
const gameRange = ref<Range>(null)
const gameQuery = reactive({ userUid: '', logType: '', page: 1, pageSize: 20 })
const gameFiltered = computed(() => !!(gameQuery.userUid || gameQuery.logType || gameRange.value))

async function loadGame(): Promise<void> {
  if (!checkUid(gameQuery.userUid)) return
  gameLoading.value = true
  try {
    const result = await listGameLogs({
      page: gameQuery.page,
      pageSize: gameQuery.pageSize,
      userUid: gameQuery.userUid || undefined,
      logType: gameQuery.logType || undefined,
      ...rangeParams(gameRange.value),
    })
    gameRows.value = result.items
    gameTotal.value = result.total
    gameLoaded.value = true
  } catch {
    // 错误提示已由 http 层给出；保留当前列表
  } finally {
    gameLoading.value = false
  }
}

function searchGame(): void {
  gameQuery.page = 1
  void loadGame()
}

// ---------- 抽卡记录 ----------
const gachaLoading = ref(false)
const gachaLoaded = ref(false)
const gachaRows = ref<GachaLogItem[]>([])
const gachaTotal = ref(0)
const gachaRange = ref<Range>(null)
const gachaQuery = reactive<{ userUid: string; gachaTid: number | undefined; page: number; pageSize: number }>({
  userUid: '',
  gachaTid: undefined,
  page: 1,
  pageSize: 20,
})

async function loadGacha(): Promise<void> {
  if (!checkUid(gachaQuery.userUid)) return
  gachaLoading.value = true
  try {
    const result = await listGachaLogs({
      page: gachaQuery.page,
      pageSize: gachaQuery.pageSize,
      userUid: gachaQuery.userUid || undefined,
      gachaTid: gachaQuery.gachaTid ?? undefined,
      ...rangeParams(gachaRange.value),
    })
    gachaRows.value = result.items
    gachaTotal.value = result.total
    gachaLoaded.value = true
  } catch {
    // 错误提示已由 http 层给出；保留当前列表
  } finally {
    gachaLoading.value = false
  }
}

function searchGacha(): void {
  gachaQuery.page = 1
  void loadGacha()
}

function onTabChange(name: string | number): void {
  if (name === 'game' && !gameLoaded.value) void loadGame()
  if (name === 'gacha' && !gachaLoaded.value) void loadGacha()
}

onMounted(async () => {
  void loadOps()
  try {
    meta.value = await fetchLogMeta()
  } catch {
    // 筛选项加载失败（已有错误提示）不影响日志查询
  }
})
</script>

<style scoped>
.log-detail {
  padding: 4px 16px 4px 48px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.player-name {
  margin-left: 8px;
}

.empty-tip {
  margin-bottom: 12px;
}

.toolbar .tid-input {
  width: 140px;
}
</style>
