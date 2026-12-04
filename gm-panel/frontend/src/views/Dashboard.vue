<template>
  <div class="page">
    <el-alert
      v-if="overview?.maintenanceActive"
      title="服务器当前处于维护模式，玩家无法进入游戏"
      type="warning"
      show-icon
      :closable="false"
    >
      <router-link to="/announcement">前往「公告与维护」查看或关闭</router-link>
    </el-alert>
    <el-alert
      v-if="pollError"
      :title="`实时数据刷新失败：${pollError}，将自动重试`"
      type="error"
      show-icon
      :closable="false"
    />

    <el-row :gutter="16" class="stat-row">
      <el-col :xs="24" :sm="12" :lg="6">
        <StatCard
          :title="overview?.onlineSource === 'LastLogin' ? '在线玩家（估算）' : '在线玩家'"
          :value="num(overview?.onlinePlayers)"
          :sub="onlineSub"
          icon="Connection"
          color="#67c23a"
        />
      </el-col>
      <el-col :xs="24" :sm="12" :lg="6">
        <StatCard
          title="今日注册"
          :value="num(overview?.todayRegistrations)"
          :sub="`累计注册 ${num(overview?.totalRegistrations)}`"
          icon="UserFilled"
          color="#4c8dff"
        />
      </el-col>
      <el-col :xs="24" :sm="12" :lg="6">
        <StatCard title="今日登录玩家" :value="num(overview?.todayLoginPlayers)" :sub="loginSub" icon="Key" color="#e6a23c" />
      </el-col>
      <el-col :xs="24" :sm="12" :lg="6">
        <StatCard title="封禁中玩家" :value="num(overview?.activeBans)" sub="当前生效的封禁记录" icon="Lock" color="#f56c6c" />
      </el-col>
    </el-row>

    <el-row :gutter="16">
      <el-col :xs="24" :lg="15">
        <el-card shadow="never" class="page-card">
          <template #header>
            <div class="card-header">
              <span>注册 / 登录趋势</span>
              <el-radio-group v-model="trendDays" size="small" @change="loadTrend">
                <el-radio-button :value="7">近7天</el-radio-button>
                <el-radio-button :value="14">近14天</el-radio-button>
                <el-radio-button :value="30">近30天</el-radio-button>
              </el-radio-group>
            </div>
          </template>
          <div v-loading="trendLoading">
            <TrendChart :data="trend" />
          </div>
          <div v-if="overview && !overview.loginLogAvailable" class="status-note text-muted">
            游戏服尚未写入登录日志（game_log），图中「登录次数 / 活跃玩家」暂无数据；注册数取自玩家表，不受影响。
          </div>
        </el-card>
      </el-col>

      <el-col :xs="24" :lg="9">
        <el-card shadow="never" class="page-card status-card">
          <template #header>
            <div class="card-header">
              <span>服务器状态</span>
              <el-tag v-if="status" :type="status.databaseOk ? 'success' : 'danger'" size="small" effect="dark">
                数据库{{ status.databaseOk ? '正常' : '异常' }}
              </el-tag>
            </div>
          </template>
          <div class="gauges">
            <div class="gauge">
              <el-progress type="dashboard" :width="112" :percentage="cpuPercent" :color="gaugeColor(cpuPercent)">
                <template #default>
                  <div class="gauge-value">{{ status?.cpuUsagePercent == null ? '-' : `${cpuPercent}%` }}</div>
                  <div class="gauge-label">CPU</div>
                </template>
              </el-progress>
              <div class="text-muted">{{ status ? `${status.cpuCores} 核` : '-' }}</div>
            </div>
            <div class="gauge">
              <el-progress type="dashboard" :width="112" :percentage="memPercent" :color="gaugeColor(memPercent)">
                <template #default>
                  <div class="gauge-value">{{ status?.memoryUsagePercent == null ? '-' : `${memPercent}%` }}</div>
                  <div class="gauge-label">内存</div>
                </template>
              </el-progress>
              <div class="text-muted">
                {{ status ? `${formatBytes(status.memoryUsedBytes)} / ${formatBytes(status.memoryTotalBytes)}` : '-' }}
              </div>
            </div>
          </div>
          <el-descriptions :column="1" size="small" border class="status-desc">
            <el-descriptions-item label="运行时间">{{ formatDuration(status?.uptimeSeconds) }}</el-descriptions-item>
            <el-descriptions-item label="启动时间">{{ formatDateTime(status?.startedAt) }}</el-descriptions-item>
            <el-descriptions-item label="进程内存">{{ formatBytes(status?.processMemoryBytes) }}</el-descriptions-item>
            <el-descriptions-item label="数据库延迟">
              {{ status?.databaseLatencyMs == null ? '-' : `${status.databaseLatencyMs} ms` }}
            </el-descriptions-item>
            <el-descriptions-item label="主机">{{ status?.machineName ?? '-' }}</el-descriptions-item>
            <el-descriptions-item label="系统">{{ status?.osDescription ?? '-' }}</el-descriptions-item>
          </el-descriptions>
          <div class="status-note text-muted">以上为 GM 后台 API 所在主机的指标</div>
        </el-card>
      </el-col>
    </el-row>

    <el-card shadow="never" class="page-card">
      <template #header>
        <div class="card-header">
          <span>最近操作日志</span>
          <router-link to="/logs">查看全部</router-link>
        </div>
      </template>
      <el-table :data="logs" size="small" empty-text="暂无操作记录">
        <el-table-column label="时间" width="170">
          <template #default="{ row }: { row: OperationLogItem }">{{ formatDateTime(row.createdAt) }}</template>
        </el-table-column>
        <el-table-column prop="gmUsername" label="操作人" width="130" show-overflow-tooltip />
        <el-table-column label="模块" width="110">
          <template #default="{ row }: { row: OperationLogItem }">
            <el-tag size="small" type="info">{{ moduleLabel(row.module) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="summary" label="操作内容" min-width="260" show-overflow-tooltip />
        <el-table-column prop="ip" label="IP" width="140" show-overflow-tooltip />
      </el-table>
    </el-card>
  </div>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import StatCard from '@/components/StatCard.vue'
import TrendChart from '@/components/TrendChart.vue'
import { fetchOverview, fetchRecentLogs, fetchServerStatus, fetchTrend } from '@/api/dashboard'
import { ApiError } from '@/api/http'
import type { DashboardOverview, OperationLogItem, ServerStatus, TrendPoint } from '@/api/types'
import { moduleLabel } from '@/utils/constants'
import { formatBytes, formatDateTime, formatDuration, formatNumber } from '@/utils/format'

/** 实时数据轮询间隔（秒） */
const POLL_SECONDS = 5

const overview = ref<DashboardOverview | null>(null)
const status = ref<ServerStatus | null>(null)
const logs = ref<OperationLogItem[]>([])
const trend = ref<TrendPoint[]>([])
const trendDays = ref(7)
const trendLoading = ref(false)
const pollError = ref('')

let timer: number | undefined
let tick = 0
let disposed = false

const onlineSub = computed(() => {
  const o = overview.value
  if (!o) return ''
  return o.onlineSource === 'Heartbeat'
    ? `近 ${o.onlineWindowMinutes} 分钟内有心跳 · 每 ${POLL_SECONDS} 秒刷新`
    : `游戏服未上报心跳，按近 ${o.onlineWindowMinutes} 分钟内登录估算`
})

const loginSub = computed(() => {
  const o = overview.value
  if (!o) return ''
  return o.loginLogAvailable
    ? `今日登录 ${formatNumber(o.todayLogins)} 次 · 累计登录 ${formatNumber(o.totalLogins)} 次`
    : '登录次数需游戏服写入登录日志后才有统计'
})

const cpuPercent = computed(() => Math.round(status.value?.cpuUsagePercent ?? 0))
const memPercent = computed(() => Math.round(status.value?.memoryUsagePercent ?? 0))

function num(value: number | undefined): string {
  return value === undefined ? '-' : formatNumber(value)
}

function gaugeColor(percent: number): string {
  if (percent >= 90) return '#f56c6c'
  if (percent >= 70) return '#e6a23c'
  return '#67c23a'
}

/** 轮询：失败时在页面顶部显示错误条而不是反复弹消息；下一轮成功后自动消失 */
async function poll(): Promise<void> {
  try {
    const silent = { silent: true }
    const includeLogs = tick % 6 === 0
    tick++
    const [o, s, l] = await Promise.all([
      fetchOverview(silent),
      fetchServerStatus(silent),
      includeLogs ? fetchRecentLogs(10, silent) : Promise.resolve(null),
    ])
    if (disposed) return
    overview.value = o
    status.value = s
    if (l) logs.value = l
    pollError.value = ''
  } catch (error) {
    if (disposed) return
    pollError.value = error instanceof ApiError ? error.message : '未知错误'
  } finally {
    if (!disposed) timer = window.setTimeout(poll, POLL_SECONDS * 1000)
  }
}

async function loadTrend(): Promise<void> {
  trendLoading.value = true
  try {
    trend.value = await fetchTrend(trendDays.value)
  } catch {
    // 错误提示已由 http 层给出，保留上一次的图表数据
  } finally {
    trendLoading.value = false
  }
}

onMounted(() => {
  void poll()
  void loadTrend()
})

onBeforeUnmount(() => {
  disposed = true
  window.clearTimeout(timer)
})
</script>

<style scoped>
.stat-row .el-col {
  margin-bottom: 16px;
}

.stat-row {
  margin-bottom: -16px;
}

.el-row > .el-col {
  margin-bottom: 0;
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  font-weight: 600;
}

.card-header a {
  font-weight: 400;
  font-size: 13px;
}

.gauges {
  display: flex;
  justify-content: space-around;
  gap: 16px;
  margin-bottom: 16px;
  text-align: center;
}

.gauge-value {
  font-size: 20px;
  font-weight: 600;
}

.gauge-label {
  margin-top: 2px;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.status-desc :deep(.el-descriptions__label) {
  width: 92px;
}

.status-note {
  margin-top: 10px;
  font-size: 12px;
}

@media (max-width: 1199px) {
  .status-card {
    margin-top: 16px;
  }
}
</style>
