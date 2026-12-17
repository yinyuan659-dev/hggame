<template>
  <el-card shadow="never">
    <div class="toolbar">
      <el-input v-model="query.q" placeholder="搜索邮箱 / MMID" clearable style="width:280px" @keyup.enter="search" @clear="search" />
      <el-button type="primary" @click="search"><el-icon><Search /></el-icon>&nbsp;查询</el-button>
    </div>
    <el-table :data="items" v-loading="loading" stripe border>
      <el-table-column prop="email" label="邮箱" min-width="220"><template #default="{ row }">{{ row.email || '—' }}</template></el-table-column>
      <el-table-column label="MMID(存档 UUID)" min-width="420">
        <template #default="{ row }">
          <el-link v-if="row.mmid" type="primary" @click="$router.push({ name: 'profile', params: { uuid: row.mmid } })">{{ row.mmid }}</el-link>
          <span v-else>—(未登录过游戏)</span>
        </template>
      </el-table-column>
      <el-table-column label="已验证" width="90" align="center">
        <template #default="{ row }"><el-tag :type="row.verified ? 'success' : 'warning'" size="small">{{ row.verified ? '是' : '否' }}</el-tag></template>
      </el-table-column>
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
const { query, items, total, loading, load, search, onSize, onPage } = usePaged(api.accounts)
onMounted(load)
</script>

<style scoped>
.toolbar { display: flex; gap: 12px; margin-bottom: 14px; }
.pager { margin-top: 14px; justify-content: flex-end; }
</style>
