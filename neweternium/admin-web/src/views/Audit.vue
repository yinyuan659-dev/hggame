<template>
  <el-card shadow="never">
    <div class="toolbar">
      <el-input v-model="query.q" placeholder="搜索 UUID / 操作人 / 类型" clearable style="width:280px" @keyup.enter="search" @clear="search" />
      <el-button type="primary" @click="search"><el-icon><Search /></el-icon>&nbsp;查询</el-button>
      <el-button @click="load"><el-icon><Refresh /></el-icon>&nbsp;刷新</el-button>
    </div>
    <el-table :data="items" v-loading="loading" stripe border>
      <el-table-column prop="time" label="时间" width="180" />
      <el-table-column label="类型" width="110" align="center">
        <template #default="{ row }">
          <el-tag :type="row.action === 'MAIL' ? 'success' : 'warning'" size="small">{{ row.action === 'MAIL' ? '在线邮件' : row.action === 'GRANT' ? '离线发放' : row.action }}</el-tag>
        </template>
      </el-table-column>
      <el-table-column prop="who" label="操作人" width="170" />
      <el-table-column prop="detail" label="详情" min-width="400" show-overflow-tooltip />
    </el-table>
    <el-pagination class="pager" background layout="total, sizes, prev, pager, next, jumper"
                   :total="total" :current-page="query.page" :page-size="query.size" :page-sizes="[10, 20, 50, 100]"
                   @current-change="onPage" @size-change="onSize" />
  </el-card>
</template>

<script setup>
import { onMounted } from 'vue'
import { api } from '../api'
import { usePaged } from '../usePaged'
const { query, items, total, loading, load, search, onSize, onPage } = usePaged(api.audit)
onMounted(load)
</script>

<style scoped>
.toolbar { display: flex; gap: 12px; margin-bottom: 14px; }
.pager { margin-top: 14px; justify-content: flex-end; }
</style>
