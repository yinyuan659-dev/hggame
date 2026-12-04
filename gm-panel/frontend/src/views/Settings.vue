<template>
  <div class="page">
    <el-row :gutter="16">
      <el-col :xs="24" :lg="10">
        <el-card shadow="never" class="page-card">
          <template #header><span class="card-title">我的账号</span></template>
          <el-descriptions v-if="auth.user" :column="1" border size="small">
            <el-descriptions-item label="登录账号">{{ auth.user.username }}</el-descriptions-item>
            <el-descriptions-item label="显示名称">{{ auth.user.displayName }}</el-descriptions-item>
            <el-descriptions-item label="角色">
              <el-tag :type="ROLE_TAG_TYPES[auth.user.role]" size="small" effect="dark">{{ ROLE_LABELS[auth.user.role] }}</el-tag>
            </el-descriptions-item>
          </el-descriptions>

          <el-divider content-position="left">修改密码</el-divider>
          <el-form ref="pwdFormRef" :model="pwdForm" :rules="pwdRules" label-width="90px">
            <el-form-item label="当前密码" prop="oldPassword">
              <el-input v-model="pwdForm.oldPassword" type="password" show-password autocomplete="current-password" />
            </el-form-item>
            <el-form-item label="新密码" prop="newPassword">
              <el-input v-model="pwdForm.newPassword" type="password" show-password autocomplete="new-password" />
            </el-form-item>
            <el-form-item label="确认新密码" prop="confirm">
              <el-input v-model="pwdForm.confirm" type="password" show-password autocomplete="new-password" />
            </el-form-item>
            <el-form-item>
              <el-button type="primary" :loading="pwdSaving" @click="submitPassword">修改密码</el-button>
            </el-form-item>
          </el-form>
        </el-card>

        <el-card shadow="never" class="page-card block-gap">
          <template #header><span class="card-title">角色权限说明</span></template>
          <el-table :data="ROLE_MATRIX" size="small" border>
            <el-table-column prop="feature" label="功能" min-width="150" />
            <el-table-column v-for="role in ROLES" :key="role" :label="ROLE_LABELS[role]" align="center" min-width="90">
              <template #default="{ row }: { row: RoleRow }">
                <el-icon v-if="row[role]" color="var(--el-color-success)"><Check /></el-icon>
                <span v-else class="text-muted">—</span>
              </template>
            </el-table-column>
          </el-table>
        </el-card>
      </el-col>

      <el-col :xs="24" :lg="14">
        <el-card shadow="never" class="page-card block-gap-mobile">
          <template #header>
            <div class="card-header">
              <span class="card-title">GM 账号管理</span>
              <el-button v-if="auth.isSuperAdmin" type="primary" size="small" :icon="Plus" @click="openAccount()">新建账号</el-button>
            </div>
          </template>
          <el-alert v-if="!auth.isSuperAdmin" title="只有超级管理员可以管理 GM 账号" type="info" show-icon :closable="false" />
          <template v-else>
            <el-table v-loading="accountsLoading" :data="accounts" size="small" empty-text="暂无账号">
              <el-table-column prop="username" label="账号" min-width="110" show-overflow-tooltip />
              <el-table-column prop="displayName" label="显示名称" min-width="110" show-overflow-tooltip />
              <el-table-column label="角色" width="120">
                <template #default="{ row }: { row: GmAccountItem }">
                  <el-tag :type="ROLE_TAG_TYPES[row.role]" size="small">{{ ROLE_LABELS[row.role] }}</el-tag>
                </template>
              </el-table-column>
              <el-table-column label="状态" width="80">
                <template #default="{ row }: { row: GmAccountItem }">
                  <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small">{{ row.isEnabled ? '启用' : '禁用' }}</el-tag>
                </template>
              </el-table-column>
              <el-table-column label="最近登录" min-width="170">
                <template #default="{ row }: { row: GmAccountItem }">
                  <div>{{ formatDateTime(row.lastLoginAt, '从未登录') }}</div>
                  <div v-if="row.lastLoginIp" class="text-muted mono">{{ row.lastLoginIp }}</div>
                </template>
              </el-table-column>
              <el-table-column label="操作" width="180" fixed="right">
                <template #default="{ row }: { row: GmAccountItem }">
                  <el-button link type="primary" @click="openAccount(row)">编辑</el-button>
                  <el-button link type="warning" @click="resetPassword(row)">重置密码</el-button>
                  <el-button link type="danger" :disabled="row.id === auth.user?.id" @click="removeAccount(row)">删除</el-button>
                </template>
              </el-table-column>
            </el-table>
          </template>
        </el-card>

        <el-card shadow="never" class="page-card block-gap">
          <template #header><span class="card-title">系统信息</span></template>
          <el-descriptions v-loading="statusLoading" :column="1" border size="small">
            <el-descriptions-item label="运行环境">{{ status?.environment ?? '-' }}</el-descriptions-item>
            <el-descriptions-item label="运行时">{{ status?.runtimeVersion ?? '-' }}</el-descriptions-item>
            <el-descriptions-item label="主机 / 系统">{{ status ? `${status.machineName} · ${status.osDescription}` : '-' }}</el-descriptions-item>
            <el-descriptions-item label="数据库">
              <el-tag v-if="status" :type="status.databaseOk ? 'success' : 'danger'" size="small">
                {{ status.databaseOk ? `连接正常（${status.databaseLatencyMs} ms）` : '连接异常' }}
              </el-tag>
              <span v-else>-</span>
            </el-descriptions-item>
            <el-descriptions-item label="API 启动时间">{{ formatDateTime(status?.startedAt) }}</el-descriptions-item>
            <el-descriptions-item label="已运行">{{ formatDuration(status?.uptimeSeconds) }}</el-descriptions-item>
            <el-descriptions-item label="服务器时间">{{ formatDateTime(status?.serverTime) }}</el-descriptions-item>
          </el-descriptions>
        </el-card>
      </el-col>
    </el-row>

    <!-- 账号编辑 -->
    <el-dialog v-model="accountDialog.visible" :title="accountDialog.id ? '编辑 GM 账号' : '新建 GM 账号'" width="480px" :close-on-click-modal="false">
      <el-form ref="accountFormRef" :model="accountDialog.form" :rules="accountRules" label-width="90px">
        <el-form-item label="登录账号" prop="username">
          <el-input v-model.trim="accountDialog.form.username" :disabled="!!accountDialog.id" maxlength="32" placeholder="3-32 位字母、数字、下划线" />
        </el-form-item>
        <el-form-item v-if="!accountDialog.id" label="初始密码" prop="password">
          <el-input v-model="accountDialog.form.password" type="password" show-password autocomplete="new-password" placeholder="至少 8 位，需同时包含字母和数字" />
        </el-form-item>
        <el-form-item label="显示名称" prop="displayName">
          <el-input v-model.trim="accountDialog.form.displayName" maxlength="32" />
        </el-form-item>
        <el-form-item label="角色" prop="role">
          <el-select v-model="accountDialog.form.role" style="width: 100%">
            <el-option v-for="role in ROLES" :key="role" :label="ROLE_LABELS[role]" :value="role" />
          </el-select>
        </el-form-item>
        <el-form-item v-if="accountDialog.id" label="启用">
          <el-switch v-model="accountDialog.form.isEnabled" :disabled="accountDialog.id === auth.user?.id" />
          <span v-if="accountDialog.id === auth.user?.id" class="text-muted unit">不能禁用自己</span>
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="accountDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="accountSaving" @click="submitAccount">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage, ElMessageBox, type FormInstance, type FormRules } from 'element-plus'
import { Check, Plus } from '@element-plus/icons-vue'
import {
  changePassword,
  createAccount,
  deleteAccount,
  listAccounts,
  resetAccountPassword,
  updateAccount,
} from '@/api/auth'
import { fetchServerStatus } from '@/api/dashboard'
import type { GmAccountItem, GmRole, ServerStatus } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { ROLE_LABELS, ROLE_TAG_TYPES } from '@/utils/constants'
import { formatDateTime, formatDuration } from '@/utils/format'

type RoleRow = { feature: string } & Record<GmRole, boolean>

const ROLES: GmRole[] = ['SuperAdmin', 'Admin', 'Operator']

const ROLE_MATRIX: RoleRow[] = [
  { feature: '查看仪表盘 / 玩家 / 配置 / 日志', SuperAdmin: true, Admin: true, Operator: true },
  { feature: '修改玩家数据、封禁 / 解封', SuperAdmin: true, Admin: true, Operator: false },
  { feature: '发送邮件、管理模板', SuperAdmin: true, Admin: true, Operator: false },
  { feature: '修改游戏常量 / 抽卡 / 商店 / 数值表', SuperAdmin: true, Admin: true, Operator: false },
  { feature: '发布公告、开关维护模式', SuperAdmin: true, Admin: true, Operator: false },
  { feature: '管理 GM 账号', SuperAdmin: true, Admin: false, Operator: false },
]

/** 与后端一致：至少 8 位，同时包含字母和数字 */
const PASSWORD_PATTERN = /^(?=.*[A-Za-z])(?=.*\d).{8,64}$/
const PASSWORD_MESSAGE = '密码需 8-64 位，且同时包含字母和数字'

const auth = useAuthStore()
const router = useRouter()

// ---------- 修改密码 ----------
const pwdFormRef = ref<FormInstance>()
const pwdSaving = ref(false)
const pwdForm = reactive({ oldPassword: '', newPassword: '', confirm: '' })

const pwdRules: FormRules = {
  oldPassword: [{ required: true, message: '请输入当前密码', trigger: 'blur' }],
  newPassword: [
    { required: true, message: '请输入新密码', trigger: 'blur' },
    { pattern: PASSWORD_PATTERN, message: PASSWORD_MESSAGE, trigger: 'blur' },
    {
      validator: (_rule, value: string, callback) => {
        if (value && value === pwdForm.oldPassword) callback(new Error('新密码不能与当前密码相同'))
        else callback()
      },
      trigger: 'blur',
    },
  ],
  confirm: [
    {
      validator: (_rule, value: string, callback) => {
        if (!value) callback(new Error('请再次输入新密码'))
        else if (value !== pwdForm.newPassword) callback(new Error('两次输入的新密码不一致'))
        else callback()
      },
      trigger: 'blur',
    },
  ],
}

async function submitPassword(): Promise<void> {
  if (!pwdFormRef.value) return
  const valid = await pwdFormRef.value.validate().catch(() => false)
  if (!valid) return

  pwdSaving.value = true
  try {
    await changePassword(pwdForm.oldPassword, pwdForm.newPassword)
    // 修改密码后旧 token 立即失效，需要重新登录
    ElMessage.success('密码已修改，请使用新密码重新登录')
    auth.logout()
    await router.replace({ name: 'login' })
  } catch {
    // 错误提示已由 http 层给出（例如当前密码错误）
  } finally {
    pwdSaving.value = false
  }
}

// ---------- GM 账号管理 ----------
const accountsLoading = ref(false)
const accountSaving = ref(false)
const accounts = ref<GmAccountItem[]>([])
const accountFormRef = ref<FormInstance>()
const accountDialog = reactive({
  visible: false,
  id: null as number | null,
  form: { username: '', password: '', displayName: '', role: 'Operator' as GmRole, isEnabled: true },
})

const accountRules: FormRules = {
  username: [
    { required: true, message: '请输入登录账号', trigger: 'blur' },
    { pattern: /^[A-Za-z0-9_]{3,32}$/, message: '账号为 3-32 位字母、数字或下划线', trigger: 'blur' },
  ],
  password: [
    { required: true, message: '请输入初始密码', trigger: 'blur' },
    { pattern: PASSWORD_PATTERN, message: PASSWORD_MESSAGE, trigger: 'blur' },
  ],
  displayName: [{ required: true, whitespace: true, message: '请输入显示名称', trigger: 'blur' }],
  role: [{ required: true, message: '请选择角色', trigger: 'change' }],
}

async function loadAccounts(): Promise<void> {
  if (!auth.isSuperAdmin) return
  accountsLoading.value = true
  try {
    accounts.value = await listAccounts()
  } catch {
    // 错误提示已由 http 层给出
  } finally {
    accountsLoading.value = false
  }
}

function openAccount(row?: GmAccountItem): void {
  accountDialog.id = row?.id ?? null
  accountDialog.form = row
    ? { username: row.username, password: '', displayName: row.displayName, role: row.role, isEnabled: row.isEnabled }
    : { username: '', password: '', displayName: '', role: 'Operator', isEnabled: true }
  accountDialog.visible = true
  accountFormRef.value?.clearValidate()
}

async function submitAccount(): Promise<void> {
  if (!accountFormRef.value) return
  const valid = await accountFormRef.value.validate().catch(() => false)
  if (!valid) return

  const { username, password, displayName, role, isEnabled } = accountDialog.form
  accountSaving.value = true
  try {
    if (accountDialog.id) {
      await updateAccount(accountDialog.id, { displayName, role, isEnabled })
      // 改了自己的角色/名称后，刷新当前登录信息（角色变更会使旧 token 失效并跳回登录页）
      if (accountDialog.id === auth.user?.id) await auth.loadUser()
    } else {
      await createAccount({ username, password, displayName, role })
    }
    ElMessage.success('账号已保存')
    accountDialog.visible = false
    await loadAccounts()
  } catch {
    // 错误提示已由 http 层给出，保留弹窗便于修改
  } finally {
    accountSaving.value = false
  }
}

async function resetPassword(row: GmAccountItem): Promise<void> {
  let password: string
  try {
    const result = await ElMessageBox.prompt(`为账号「${row.username}」设置新密码（${PASSWORD_MESSAGE}）`, '重置密码', {
      inputType: 'password',
      inputPattern: PASSWORD_PATTERN,
      inputErrorMessage: PASSWORD_MESSAGE,
      confirmButtonText: '确认重置',
      type: 'warning',
    })
    password = result.value
  } catch {
    return // 用户取消
  }
  try {
    await resetAccountPassword(row.id, password)
    if (row.id === auth.user?.id) {
      ElMessage.success('密码已重置，请使用新密码重新登录')
      auth.logout()
      await router.replace({ name: 'login' })
      return
    }
    ElMessage.success(`账号「${row.username}」的密码已重置，该账号需重新登录`)
  } catch {
    // 错误提示已由 http 层给出
  }
}

async function removeAccount(row: GmAccountItem): Promise<void> {
  try {
    await ElMessageBox.confirm(`确定删除 GM 账号「${row.username}」吗？其历史操作日志会保留。`, '删除账号', { type: 'warning' })
  } catch {
    return // 用户取消
  }
  try {
    await deleteAccount(row.id)
    ElMessage.success('账号已删除')
    await loadAccounts()
  } catch {
    // 错误提示已由 http 层给出
  }
}

// ---------- 系统信息 ----------
const statusLoading = ref(false)
const status = ref<ServerStatus | null>(null)

async function loadStatus(): Promise<void> {
  statusLoading.value = true
  try {
    status.value = await fetchServerStatus()
  } catch {
    // 错误提示已由 http 层给出
  } finally {
    statusLoading.value = false
  }
}

onMounted(() => {
  void loadAccounts()
  void loadStatus()
})
</script>

<style scoped>
.card-title {
  font-weight: 600;
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.block-gap {
  margin-top: 16px;
}

.unit {
  margin-left: 10px;
  font-size: 12px;
}

@media (max-width: 1199px) {
  .block-gap-mobile {
    margin-top: 16px;
  }
}
</style>
