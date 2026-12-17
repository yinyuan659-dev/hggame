<template>
  <el-card shadow="never">
    <div class="toolbar">
      <el-input v-model="query.q" placeholder="搜索 UUID / 邮箱 / 角色名" clearable style="width:280px" @keyup.enter="search" @clear="search" />
      <el-checkbox v-model="onlineOnly" @change="search">只看在线</el-checkbox>
      <el-button type="primary" @click="search"><el-icon><Search /></el-icon>&nbsp;查询</el-button>
      <el-button @click="load"><el-icon><Refresh /></el-icon>&nbsp;刷新</el-button>
    </div>
    <el-table :data="items" v-loading="loading" stripe border style="width:100%">
      <el-table-column label="UUID" min-width="230">
        <template #default="{ row }"><el-link type="primary" @click="open(row.uuid)">{{ row.uuid }}</el-link></template>
      </el-table-column>
      <el-table-column prop="email" label="账号" min-width="170"><template #default="{ row }">{{ row.email || '—' }}</template></el-table-column>
      <el-table-column label="角色" min-width="220">
        <template #default="{ row }">
          <el-tag v-for="h in row.heroes" :key="h.name" size="small" class="hero">{{ h.name }} · {{ h.class }} · L{{ h.level }}</el-tag>
        </template>
      </el-table-column>
      <el-table-column prop="gems" label="宝石" width="100" align="right" />
      <el-table-column prop="gold" label="金币" width="110" align="right" />
      <el-table-column label="最后存档" width="170"><template #default="{ row }">{{ fmtTime(row.updated_at) }}</template></el-table-column>
      <el-table-column label="状态" width="80" align="center">
        <template #default="{ row }"><el-tag :type="row.online ? 'success' : 'info'" size="small">{{ row.online ? '在线' : '离线' }}</el-tag></template>
      </el-table-column>
      <el-table-column label="操作" width="90" align="center" fixed="right">
        <template #default="{ row }"><el-button link type="primary" @click="open(row.uuid)">详情</el-button></template>
      </el-table-column>
    </el-table>
    <el-pagination class="pager" background layout="total, sizes, prev, pager, next, jumper"
                   :total="total" :current-page="query.page" :page-size="query.size" :page-sizes="[10, 20, 50, 100]"
                   @current-change="onPage" @size-change="onSize" />
  </el-card>
</template>

<script setup>
import { ref, onMounted } from 'vue'
import { useRouter } from 'vue-router'
import { api, fmtTime } from '../api'
import { usePaged } from '../usePaged'

const router = useRouter()
const onlineOnly = ref(false)
const { query, items, total, loading, load, search, onSize, onPage } =
  usePaged((q) => api.profiles({ ...q, online: onlineOnly.value ? '1' : '' }))
const open = (uuid) => router.push({ name: 'profile', params: { uuid } })
onMounted(load)
</script>

<style scoped>
.toolbar { display: flex; gap: 12px; align-items: center; margin-bottom: 14px; flex-wrap: wrap; }
.hero { margin: 2px 4px 2px 0; }
.pager { margin-top: 14px; justify-content: flex-end; }
</style>
