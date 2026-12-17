<template>
  <div>
    <el-card shadow="never" class="block">
      <div class="toolbar">
        <el-input v-model="who" placeholder="输入玩家邮箱或 UUID(MMID-...)" clearable style="width:420px" @keyup.enter="find" />
        <el-button type="primary" :loading="loading" @click="find"><el-icon><Search /></el-icon>&nbsp;查找玩家</el-button>
      </div>
    </el-card>
    <template v-if="d">
      <el-card shadow="never" class="block">
        <el-descriptions :column="4" border>
          <el-descriptions-item label="UUID" :span="2">
            <el-link type="primary" @click="$router.push({ name: 'profile', params: { uuid: d.uuid } })">{{ d.uuid }}</el-link>
          </el-descriptions-item>
          <el-descriptions-item label="状态"><el-tag :type="d.online ? 'success' : 'info'" size="small">{{ d.online ? '在线' : '离线' }}</el-tag></el-descriptions-item>
          <el-descriptions-item label="账本"><el-tag :type="d.ledger.length ? 'danger' : 'success'" size="small">{{ d.ledger.length ? '异常' : '正常' }}</el-tag></el-descriptions-item>
          <el-descriptions-item label="角色" :span="2">{{ d.heroes.map(h => h.name + ' L' + h.level).join('、') }}</el-descriptions-item>
          <el-descriptions-item label="宝石">{{ d.gems }}</el-descriptions-item>
          <el-descriptions-item label="金币">{{ d.wallets.main ? d.wallets.main.balance : '-' }}</el-descriptions-item>
        </el-descriptions>
      </el-card>
      <el-card shadow="never" class="block"><GrantPanel :detail="d" @done="find" /></el-card>
    </template>
  </div>
</template>

<script setup>
import { ref } from 'vue'
import { ElMessage } from 'element-plus'
import { api } from '../api'
import GrantPanel from '../components/GrantPanel.vue'

const who = ref('')
const d = ref(null)
const loading = ref(false)
async function find() {
  if (!who.value.trim()) return
  loading.value = true
  const r = await api.resolve(who.value.trim())
  loading.value = false
  if (!r.ok) { d.value = null; return ElMessage.error(r.msg) }
  d.value = r.data
}
</script>

<style scoped>
.block { margin-bottom: 16px; }
.toolbar { display: flex; gap: 12px; }
</style>
