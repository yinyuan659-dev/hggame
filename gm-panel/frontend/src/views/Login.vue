<template>
  <div class="login-page">
    <el-card class="login-card" shadow="always">
      <div class="login-brand">
        <el-icon :size="34" color="var(--el-color-primary)"><Ship /></el-icon>
        <h1>GM 管理后台</h1>
        <p class="text-muted">请使用 GM 账号登录</p>
      </div>
      <el-form ref="formRef" :model="form" :rules="rules" size="large" @submit.prevent="submit">
        <el-form-item prop="username">
          <el-input v-model.trim="form.username" placeholder="账号" :prefix-icon="User" autocomplete="username" />
        </el-form-item>
        <el-form-item prop="password">
          <el-input
            v-model="form.password"
            type="password"
            placeholder="密码"
            :prefix-icon="Lock"
            show-password
            autocomplete="current-password"
          />
        </el-form-item>
        <el-alert v-if="errorMessage" :title="errorMessage" type="error" show-icon :closable="false" class="login-error" />
        <el-button type="primary" native-type="submit" :loading="loading" class="login-button">登 录</el-button>
      </el-form>
    </el-card>
  </div>
</template>

<script setup lang="ts">
import { reactive, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import type { FormInstance, FormRules } from 'element-plus'
import { Lock, User } from '@element-plus/icons-vue'
import { ApiError } from '@/api/http'
import { useAuthStore } from '@/stores/auth'

const auth = useAuthStore()
const route = useRoute()
const router = useRouter()

const formRef = ref<FormInstance>()
const loading = ref(false)
const errorMessage = ref('')
const form = reactive({ username: '', password: '' })

const rules: FormRules = {
  username: [{ required: true, message: '请输入账号', trigger: 'blur' }],
  password: [{ required: true, message: '请输入密码', trigger: 'blur' }],
}

async function submit(): Promise<void> {
  if (!formRef.value) return
  const valid = await formRef.value.validate().catch(() => false)
  if (!valid) return

  loading.value = true
  errorMessage.value = ''
  try {
    await auth.login(form.username, form.password)
    const redirect = typeof route.query.redirect === 'string' ? route.query.redirect : '/dashboard'
    await router.replace(redirect.startsWith('/') ? redirect : '/dashboard')
  } catch (error) {
    errorMessage.value = error instanceof ApiError ? error.message : '登录失败，请稍后重试'
  } finally {
    loading.value = false
  }
}
</script>

<style scoped>
.login-page {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 100%;
  padding: 16px;
  background:
    radial-gradient(900px 500px at 15% 10%, rgba(76, 141, 255, 0.16), transparent 60%),
    radial-gradient(700px 500px at 90% 90%, rgba(103, 194, 58, 0.08), transparent 60%),
    var(--el-bg-color-page);
}

.login-card {
  width: 100%;
  max-width: 400px;
  border-radius: 12px;
  padding: 12px 8px;
}

.login-brand {
  text-align: center;
  margin-bottom: 24px;
}

.login-brand h1 {
  margin: 10px 0 6px;
  font-size: 22px;
  letter-spacing: 2px;
}

.login-brand p {
  margin: 0;
  font-size: 13px;
}

.login-error {
  margin-bottom: 16px;
}

.login-button {
  width: 100%;
}
</style>
