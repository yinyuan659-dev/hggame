<template>
  <div class="page">
    <el-card shadow="never" class="page-card">
      <div class="toolbar">
        <el-input
          v-model.trim="query.keyword"
          placeholder="搜索 UID / 账号UID / 昵称 / 原因"
          clearable
          :prefix-icon="Search"
          @keyup.enter="search"
          @clear="search"
        />
        <el-select v-model="query.status" placeholder="全部状态" clearable @change="search">
          <el-option label="封禁中" value="Active" />
          <el-option label="已到期" value="Expired" />
          <el-option label="已解封" value="Lifted" />
        </el-select>
        <el-button type="primary" :icon="Search" @click="search">查询</el-button>
        <el-button :icon="Refresh" @click="load">刷新</el-button>
        <span class="spacer"></span>
        <el-button v-if="auth.canWrite" type="danger" :icon="Lock" @click="banVisible = true">封禁玩家</el-button>
      </div>

      <el-table v-loading="loading" :data="rows" empty-text="没有封禁记录">
        <el-table-column label="状态" width="100">
          <template #default="{ row }: { row: BanItem }">
            <el-tag :type="STATUS[row.status].type" size="small" :effect="row.status === 'Active' ? 'dark' : 'light'">
              {{ STATUS[row.status].label }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="玩家" min-width="240">
          <template #default="{ row }: { row: BanItem }">
            <router-link :to="`/players/${row.userUid}`" class="mono">{{ row.userUid }}</router-link>
            <span class="player-name">{{ row.playerName }}</span>
          </template>
        </el-table-column>
        <el-table-column prop="reason" label="封禁原因" min-width="220" show-overflow-tooltip />
        <el-table-column label="开始时间" width="170">
          <template #default="{ row }: { row: BanItem }">{{ formatDateTime(row.startAt) }}</template>
        </el-table-column>
        <el-table-column label="结束时间" width="170">
          <template #default="{ row }: { row: BanItem }">
            <span v-if="row.endAt">{{ formatDateTime(row.endAt) }}</span>
            <el-tag v-else type="danger" size="small">永久</el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="createdBy" label="操作人" width="120" show-overflow-tooltip />
        <el-table-column label="解封信息" min-width="220" show-overflow-tooltip>
          <template #default="{ row }: { row: BanItem }">
            <span v-if="row.liftedAt">{{ row.liftedBy }} · {{ formatDateTime(row.liftedAt) }} · {{ row.liftReason || '-' }}</span>
            <span v-else class="text-muted">-</span>
          </template>
        </el-table-column>
        <el-table-column v-if="auth.canWrite" label="操作" width="90" fixed="right">
          <template #default="{ row }: { row: BanItem }">
            <el-button v-if="row.status === 'Active'" link type="warning" @click="unban(row)">解封</el-button>
          </template>
        </el-table-column>
      </el-table>

      <div class="table-footer">
        <el-pagination
          v-model:current-page="query.page"
          v-model:page-size="query.pageSize"
          :total="total"
          :page-sizes="PAGE_SIZES"
          layout="total, sizes, prev, pager, next, jumper"
          background
          @change="load"
        />
      </div>
    </el-card>

    <BanDialog v-model="banVisible" @success="search" />
  </div>
</template>

<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Lock, Refresh, Search } from '@element-plus/icons-vue'
import BanDialog from '@/components/BanDialog.vue'
import { listBans, unbanPlayer, type BanQuery } from '@/api/bans'
import type { BanItem } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { PAGE_SIZES } from '@/utils/constants'
import { formatDateTime } from '@/utils/format'

const auth = useAuthStore()

const STATUS: Record<BanItem['status'], { label: string; type: 'danger' | 'info' | 'success' }> = {
  Active: { label: '封禁中', type: 'danger' },
  Expired: { label: '已到期', type: 'info' },
  Lifted: { label: '已解封', type: 'success' },
}

const loading = ref(false)
const rows = ref<BanItem[]>([])
const total = ref(0)
const query = reactive<BanQuery>({ keyword: '', status: '', page: 1, pageSize: 20 })
const banVisible = ref(false)

async function load(): Promise<void> {
  loading.value = true
  try {
    const result = await listBans({ ...query, keyword: query.keyword || undefined, status: query.status || undefined })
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

async function unban(row: BanItem): Promise<void> {
  let reason: string
  try {
    const result = await ElMessageBox.prompt(`请填写解封原因（玩家 ${row.playerName}，UID ${row.userUid}）`, '解除封禁', {
      inputPattern: /\S/,
      inputErrorMessage: '解封原因不能为空',
      confirmButtonText: '确认解封',
      type: 'warning',
    })
    reason = result.value.trim()
  } catch {
    return // 用户取消
  }
  try {
    await unbanPlayer(row.id, reason)
    ElMessage.success('已解除封禁')
    await load()
  } catch {
    // 错误提示已由 http 层给出
  }
}

onMounted(load)
</script>

<style scoped>
.player-name {
  margin-left: 8px;
}
</style>
