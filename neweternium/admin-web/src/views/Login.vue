<template>
  <div class="wrap">
    <el-card class="card" shadow="always">
      <h2>Eternium Admin</h2>
      <el-form @submit.prevent="submit">
        <el-form-item>
          <el-input v-model="pw" type="password" show-password placeholder="管理员密码" size="large" autofocus />
        </el-form-item>
        <el-button type="primary" size="large" :loading="loading" native-type="submit" style="width:100%">登录</el-button>
      </el-form>
    </el-card>
  </div>
</template>

<script setup>
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { api } from '../api'

const pw = ref('')
const loading = ref(false)
const route = useRoute()
const router = useRouter()
async function submit() {
  if (!pw.value) return
  loading.value = true
  const r = await api.login(pw.value)
  loading.value = false
  if (!r.ok) return ElMessage.error(r.msg || '登录失败')
  pw.value = ''
  router.replace(route.query.redirect || '/')
}
</script>

<style scoped>
.wrap { height: 100vh; display: flex; align-items: center; justify-content: center; background: var(--el-bg-color-page); }
.card { width: 360px; }
h2 { text-align: center; margin: 0 0 24px; }
</style>
