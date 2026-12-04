<template>
  <el-card shadow="never" class="stat-card" :body-style="{ padding: '18px 20px' }">
    <div class="stat-body">
      <div class="stat-icon" :style="{ color, background: `${color}22` }">
        <el-icon :size="24"><component :is="icon" /></el-icon>
      </div>
      <div class="stat-text">
        <div class="stat-title">{{ title }}</div>
        <div class="stat-value">{{ value }}</div>
        <div v-if="sub" class="stat-sub">{{ sub }}</div>
      </div>
    </div>
  </el-card>
</template>

<script setup lang="ts">
withDefaults(
  defineProps<{
    title: string
    value: string | number
    sub?: string
    /** 全局注册的 Element Plus 图标名 */
    icon: string
    color?: string
  }>(),
  { sub: '', color: '#4c8dff' },
)
</script>

<style scoped>
.stat-card {
  border-radius: 8px;
  height: 100%;
}

.stat-body {
  display: flex;
  align-items: center;
  gap: 16px;
}

.stat-icon {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 48px;
  height: 48px;
  border-radius: 10px;
  flex-shrink: 0;
}

.stat-text {
  min-width: 0;
}

.stat-title {
  font-size: 13px;
  color: var(--el-text-color-secondary);
}

.stat-value {
  margin-top: 4px;
  font-size: 26px;
  font-weight: 600;
  line-height: 1.2;
  font-variant-numeric: tabular-nums;
}

.stat-sub {
  margin-top: 4px;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}
</style>
