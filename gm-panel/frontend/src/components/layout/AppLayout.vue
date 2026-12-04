<template>
  <el-container class="app-layout">
    <el-aside v-if="!app.isMobile" :width="app.collapsed ? '64px' : '220px'" class="app-aside">
      <SideMenu :collapsed="app.collapsed" />
    </el-aside>
    <el-drawer
      v-else
      v-model="app.drawerOpen"
      direction="ltr"
      size="220px"
      :with-header="false"
      class="menu-drawer"
    >
      <SideMenu :collapsed="false" @navigate="app.drawerOpen = false" />
    </el-drawer>

    <el-container class="app-body">
      <el-header class="app-header">
        <el-button text class="toggle" aria-label="切换菜单" @click="app.toggleSidebar()">
          <el-icon :size="20">
            <Expand v-if="app.isMobile || app.collapsed" />
            <Fold v-else />
          </el-icon>
        </el-button>
        <span class="page-title">{{ route.meta.title }}</span>
        <div class="header-right">
          <el-tag v-if="auth.user" :type="ROLE_TAG_TYPES[auth.user.role]" effect="dark" size="small" class="role-tag">
            {{ ROLE_LABELS[auth.user.role] }}
          </el-tag>
          <el-dropdown trigger="click" @command="onCommand">
            <span class="user-entry">
              <el-avatar :size="28" class="avatar">{{ avatarText }}</el-avatar>
              <span class="user-name">{{ auth.user?.displayName || auth.user?.username }}</span>
              <el-icon><ArrowDown /></el-icon>
            </span>
            <template #dropdown>
              <el-dropdown-menu>
                <el-dropdown-item command="settings" :icon="Setting">账号与设置</el-dropdown-item>
                <el-dropdown-item command="logout" :icon="SwitchButton" divided>退出登录</el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>
        </div>
      </el-header>

      <el-main class="app-main">
        <router-view />
      </el-main>
    </el-container>
  </el-container>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ElMessageBox } from 'element-plus'
import { Setting, SwitchButton } from '@element-plus/icons-vue'
import SideMenu from './SideMenu.vue'
import { useAppStore } from '@/stores/app'
import { useAuthStore } from '@/stores/auth'
import { ROLE_LABELS, ROLE_TAG_TYPES } from '@/utils/constants'

const app = useAppStore()
const auth = useAuthStore()
const route = useRoute()
const router = useRouter()

const avatarText = computed(() => {
  const name = auth.user?.displayName || auth.user?.username || ''
  return name.slice(0, 1).toUpperCase()
})

async function onCommand(command: string): Promise<void> {
  if (command === 'settings') {
    await router.push('/settings')
    return
  }
  if (command === 'logout') {
    try {
      await ElMessageBox.confirm('确定要退出登录吗？', '退出登录', { type: 'warning' })
    } catch {
      return
    }
    auth.logout()
    await router.replace({ name: 'login' })
  }
}
</script>

<style scoped>
.app-layout {
  height: 100%;
}

.app-aside {
  border-right: 1px solid var(--el-border-color-lighter);
  transition: width 0.2s ease;
  overflow: hidden;
}

.app-body {
  min-width: 0;
}

.app-header {
  display: flex;
  align-items: center;
  gap: 8px;
  height: var(--gm-header-height);
  padding: 0 16px 0 8px;
  background: var(--gm-header-bg);
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.toggle {
  padding: 8px;
}

.page-title {
  font-size: 16px;
  font-weight: 600;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.header-right {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-left: auto;
}

.user-entry {
  display: flex;
  align-items: center;
  gap: 8px;
  cursor: pointer;
  color: var(--el-text-color-primary);
}

.avatar {
  background: var(--el-color-primary);
  font-size: 14px;
}

.app-main {
  padding: 16px;
  background: var(--el-bg-color-page);
}

@media (max-width: 768px) {
  .app-main {
    padding: 12px;
  }

  .user-name,
  .role-tag {
    display: none;
  }
}
</style>

<style>
/* 抽屉内容不在 scoped 范围内 */
.menu-drawer .el-drawer__body {
  padding: 0;
}
</style>
