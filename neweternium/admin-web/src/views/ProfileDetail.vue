<template>
  <div v-loading="loading">
    <template v-if="d">
      <el-card shadow="never" class="block">
        <template #header>
          <div class="head">
            <span>{{ d.uuid }}</span>
            <span>
              <el-tag :type="d.online ? 'success' : 'info'">{{ d.online ? '在线' : '离线' }}</el-tag>
              <el-button text @click="load"><el-icon><Refresh /></el-icon>&nbsp;刷新</el-button>
              <el-button text @click="showRaw"><el-icon><View /></el-icon>&nbsp;原始存档</el-button>
            </span>
          </div>
        </template>
        <el-descriptions :column="3" border>
          <el-descriptions-item label="宝石">{{ d.gems }}</el-descriptions-item>
          <el-descriptions-item label="累计收入 / 支出">{{ d.totalGemsReceived }} / {{ d.totalGemsSpent }}</el-descriptions-item>
          <el-descriptions-item label="金币(main)">{{ d.wallets.main ? d.wallets.main.balance : '-' }}</el-descriptions-item>
          <el-descriptions-item label="uploadCounter">{{ d.uploadCounter }}</el-descriptions-item>
          <el-descriptions-item label="最后存档">{{ fmtTime(d.updated_at) }}</el-descriptions-item>
          <el-descriptions-item label="账本">
            <el-tag v-if="!d.ledger.length" type="success" size="small">正常</el-tag>
            <el-tag v-else type="danger" size="small">{{ d.ledger.join('; ') }}</el-tag>
          </el-descriptions-item>
          <el-descriptions-item label="作弊标记" :span="3">
            <el-tag v-for="(v, k) in d.flags" :key="k" :type="v ? 'danger' : 'info'" size="small" class="flag">{{ k }}={{ v }}</el-tag>
          </el-descriptions-item>
        </el-descriptions>
      </el-card>

      <el-card shadow="never" class="block" header="角色">
        <el-table :data="d.heroes" border size="small">
          <el-table-column prop="name" label="名字" />
          <el-table-column prop="class" label="职业" />
          <el-table-column prop="level" label="等级" width="90" />
          <el-table-column prop="xp" label="当前级经验" width="120" />
          <el-table-column prop="id" label="ID" min-width="280" show-overflow-tooltip />
        </el-table>
      </el-card>

      <el-card shadow="never" class="block" header="发放"><GrantPanel :detail="d" @done="load" /></el-card>

      <el-card shadow="never" class="block" header="GM 消息记录(最近 20 条)">
        <el-table :data="d.messages" border size="small" empty-text="暂无">
          <el-table-column prop="id" label="#" width="70" />
          <el-table-column prop="type" label="类型" width="130" />
          <el-table-column prop="amount" label="数量" width="100" />
          <el-table-column prop="subject" label="标题" />
          <el-table-column label="创建" width="170"><template #default="{ row }">{{ fmtTime(row.created) }}</template></el-table-column>
          <el-table-column label="下发" width="190">
            <template #default="{ row }">
              <el-tag v-if="row.popped" type="success" size="small">已下发 {{ fmtTime(row.popped) }}</el-tag>
              <el-tag v-else type="warning" size="small">等待玩家上线</el-tag>
            </template>
          </el-table-column>
        </el-table>
      </el-card>
    </template>

    <el-dialog v-model="rawVisible" title="原始存档 JSON(只读)" width="70%" top="5vh">
      <pre class="raw">{{ raw }}</pre>
    </el-dialog>
  </div>
</template>

<script setup>
import { ref, onMounted } from 'vue'
import { useRoute } from 'vue-router'
import { ElMessage } from 'element-plus'
import { api, fmtTime } from '../api'
import GrantPanel from '../components/GrantPanel.vue'

const route = useRoute()
const d = ref(null)
const loading = ref(false)
const rawVisible = ref(false)
const raw = ref('')
async function load() {
  loading.value = true
  const r = await api.profile(route.params.uuid)
  loading.value = false
  if (!r.ok) return ElMessage.error(r.msg)
  d.value = r.data
}
async function showRaw() {
  const r = await api.profileRaw(route.params.uuid)
  if (!r.ok) return ElMessage.error(r.msg)
  raw.value = JSON.stringify(r.data, null, 2)
  rawVisible.value = true
}
onMounted(load)
</script>

<style scoped>
.block { margin-bottom: 16px; }
.head { display: flex; justify-content: space-between; align-items: center; }
.flag { margin-right: 6px; }
.raw { max-height: 70vh; overflow: auto; font-size: 12px; margin: 0; }
</style>
