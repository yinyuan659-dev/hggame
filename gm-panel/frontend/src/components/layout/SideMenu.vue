<template>
  <div class="side-menu">
    <div class="brand" :class="{ collapsed }">
      <el-icon :size="22" class="brand-icon"><Ship /></el-icon>
      <span v-if="!collapsed" class="brand-text">GM 管理后台</span>
    </div>
    <el-scrollbar class="menu-scroll">
      <el-menu
        :default-active="activePath"
        :collapse="collapsed"
        :collapse-transition="false"
        router
        class="menu"
        @select="emit('navigate')"
      >
        <el-menu-item v-for="item in items" :key="item.path" :index="item.path">
          <el-icon><component :is="item.icon" /></el-icon>
          <template #title>{{ item.title }}</template>
        </el-menu-item>
      </el-menu>
    </el-scrollbar>
  </div>
</template>

<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { menuRoutes } from '@/router'

defineProps<{ collapsed: boolean }>()
const emit = defineEmits<{ navigate: [] }>()

const route = useRoute()

const items = menuRoutes
  .filter((r) => !r.meta?.hidden)
  .map((r) => ({
    path: `/${r.path}`,
    title: r.meta?.title ?? r.path,
    icon: r.meta?.icon ?? 'Menu',
  }))

const activePath = computed(() => route.meta.activeMenu ?? route.path)
</script>

<style scoped>
.side-menu {
  display: flex;
  flex-direction: column;
  height: 100%;
  background: var(--gm-aside-bg);
}

.brand {
  display: flex;
  align-items: center;
  gap: 10px;
  height: var(--gm-header-height);
  padding: 0 20px;
  flex-shrink: 0;
  border-bottom: 1px solid var(--el-border-color-lighter);
  white-space: nowrap;
  overflow: hidden;
}

.brand.collapsed {
  justify-content: center;
  padding: 0;
}

.brand-icon {
  color: var(--el-color-primary);
}

.brand-text {
  font-size: 16px;
  font-weight: 600;
  letter-spacing: 1px;
}

.menu-scroll {
  flex: 1;
}

.menu {
  border-right: none;
  background: transparent;
}

.menu:not(.el-menu--collapse) {
  width: 100%;
}

.menu :deep(.el-menu-item) {
  height: 46px;
  margin: 4px 8px;
  border-radius: 6px;
}

.menu.el-menu--collapse :deep(.el-menu-item) {
  margin: 4px 6px;
}

.menu :deep(.el-menu-item.is-active) {
  background: var(--el-color-primary-light-9);
}
</style>
