<template>
  <div class="page">
    <el-card shadow="never" class="page-card">
      <div class="toolbar">
        <el-input
          v-model.trim="query.keyword"
          placeholder="搜索 UID / SUID / 账号UID / 昵称"
          clearable
          :prefix-icon="Search"
          @keyup.enter="search"
          @clear="search"
        />
        <el-select v-model="query.status" placeholder="全部状态" clearable @change="search">
          <el-option label="在线" value="online" />
          <el-option label="封禁中" value="banned" />
        </el-select>
        <el-button type="primary" :icon="Search" @click="search">查询</el-button>
        <el-button :icon="Refresh" @click="load">刷新</el-button>
        <span class="spacer"></span>
        <span class="text-muted">共 {{ formatNumber(total) }} 名玩家</span>
      </div>

      <el-table
        v-loading="loading"
        :data="rows"
        :default-sort="{ prop: 'createdAt', order: 'descending' }"
        empty-text="没有符合条件的玩家"
        @sort-change="onSortChange"
      >
        <el-table-column prop="userUid" label="UID" min-width="170" sortable="custom">
          <template #default="{ row }: { row: PlayerListItem }">
            <router-link :to="`/players/${row.userUid}`" class="mono">{{ row.userUid }}</router-link>
          </template>
        </el-table-column>
        <el-table-column prop="name" label="昵称" min-width="140" show-overflow-tooltip />
        <el-table-column prop="level" label="等级" width="90" sortable="custom" />
        <el-table-column prop="gold" label="金币" min-width="120" sortable="custom" align="right">
          <template #default="{ row }: { row: PlayerListItem }">{{ formatNumber(row.gold) }}</template>
        </el-table-column>
        <el-table-column prop="diamond" label="钻石" min-width="110" sortable="custom" align="right">
          <template #default="{ row }: { row: PlayerListItem }">{{ formatNumber(row.diamond) }}</template>
        </el-table-column>
        <el-table-column label="体力" width="110" align="right">
          <template #default="{ row }: { row: PlayerListItem }">{{ row.curStamina }} / {{ row.maxStamina }}</template>
        </el-table-column>
        <el-table-column label="状态" width="100">
          <template #default="{ row }: { row: PlayerListItem }">
            <el-tag v-if="row.isBanned" type="danger" size="small" effect="dark">封禁中</el-tag>
            <el-tag v-else-if="row.isOnline" type="success" size="small" effect="dark">在线</el-tag>
            <el-tag v-else type="info" size="small">离线</el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="createdAt" label="注册时间" width="170" sortable="custom">
          <template #default="{ row }: { row: PlayerListItem }">{{ formatDateTime(row.createdAt) }}</template>
        </el-table-column>
        <el-table-column prop="lastLoginAt" label="最近登录" width="170" sortable="custom">
          <template #default="{ row }: { row: PlayerListItem }">{{ formatDateTime(row.lastLoginAt) }}</template>
        </el-table-column>
        <el-table-column label="操作" width="130" fixed="right">
          <template #default="{ row }: { row: PlayerListItem }">
            <el-button link type="primary" @click="router.push(`/players/${row.userUid}`)">详情</el-button>
            <template v-if="auth.canWrite">
              <el-button v-if="!row.isBanned" link type="danger" @click="openBan(row)">封禁</el-button>
              <el-button v-else link type="warning" @click="router.push(`/players/${row.userUid}`)">解封</el-button>
            </template>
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

    <BanDialog v-model="banVisible" :user-uid="banTarget?.userUid" :player-name="banTarget?.name" @success="load" />
  </div>
</template>

<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import { Refresh, Search } from '@element-plus/icons-vue'
import BanDialog from '@/components/BanDialog.vue'
import { listPlayers, type PlayerQuery } from '@/api/players'
import type { PlayerListItem } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { PAGE_SIZES } from '@/utils/constants'
import { formatDateTime, formatNumber } from '@/utils/format'

const auth = useAuthStore()
const router = useRouter()

const loading = ref(false)
const rows = ref<PlayerListItem[]>([])
const total = ref(0)
const query = reactive<PlayerQuery>({
  keyword: '',
  status: '',
  page: 1,
  pageSize: 20,
  sortBy: 'createdAt',
  sortOrder: 'desc',
})

const banVisible = ref(false)
const banTarget = ref<PlayerListItem | null>(null)

async function load(): Promise<void> {
  loading.value = true
  try {
    const result = await listPlayers({ ...query, status: query.status || undefined, keyword: query.keyword || undefined })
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

/** 表格列的 prop 与后端 sortBy 取值一致（userUid / level / gold / diamond / createdAt / lastLoginAt） */
function onSortChange({ prop, order }: { prop: string | null; order: 'ascending' | 'descending' | null }): void {
  if (prop && order) {
    query.sortBy = prop
    query.sortOrder = order === 'ascending' ? 'asc' : 'desc'
  } else {
    query.sortBy = 'createdAt'
    query.sortOrder = 'desc'
  }
  search()
}

function openBan(row: PlayerListItem): void {
  banTarget.value = row
  banVisible.value = true
}

onMounted(load)
</script>
