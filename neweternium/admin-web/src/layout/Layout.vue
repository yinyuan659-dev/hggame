<template>
  <el-container class="layout">
    <el-aside :width="collapsed ? '64px' : '210px'" class="aside">
      <div class="logo">{{ collapsed ? 'E' : 'Eternium Admin' }}</div>
      <el-menu :default-active="active" :collapse="collapsed" :collapse-transition="false"
               :default-openeds="['players', 'gm']" router class="menu">
        <el-sub-menu index="players">
          <template #title><el-icon><User /></el-icon><span>玩家管理</span></template>
          <el-menu-item index="/players/profiles"><el-icon><Document /></el-icon><span>存档列表</span></el-menu-item>
          <el-menu-item index="/players/accounts"><el-icon><Postcard /></el-icon><span>账号列表</span></el-menu-item>
        </el-sub-menu>
        <el-sub-menu index="gm">
          <template #title><el-icon><Present /></el-icon><span>GM 运营</span></template>
          <el-menu-item index="/gm/grant"><el-icon><Coin /></el-icon><span>宝石发放</span></el-menu-item>
          <el-menu-item index="/gm/audit"><el-icon><Tickets /></el-icon><span>发放记录</span></el-menu-item>
        </el-sub-menu>
      </el-menu>
    </el-aside>
    <el-container>
      <el-header class="header">
        <div class="left">
          <el-icon class="fold" @click="collapsed = !collapsed"><component :is="collapsed ? 'Expand' : 'Fold'" /></el-icon>
          <el-breadcrumb separator="/">
            <el-breadcrumb-item v-if="$route.meta.group">{{ $route.meta.group }}</el-breadcrumb-item>
            <el-breadcrumb-item v-if="$route.meta.parent" :to="{ name: $route.meta.parent }">存档列表</el-breadcrumb-item>
            <el-breadcrumb-item>{{ $route.meta.title }}</el-breadcrumb-item>
          </el-breadcrumb>
        </div>
        <el-button text @click="logout"><el-icon><SwitchButton /></el-icon>&nbsp;退出登录</el-button>
      </el-header>
      <el-main class="main"><router-view :key="$route.fullPath" /></el-main>
    </el-container>
  </el-container>
</template>

<script setup>
import { ref, computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api } from '../api'

const route = useRoute()
const router = useRouter()
const collapsed = ref(false)
// 详情页高亮"存档列表"
const active = computed(() => (route.name === 'profile' ? '/players/profiles' : route.path))
async function logout() {
  await api.logout()
  router.replace({ name: 'login' })
}
</script>

<style scoped>
.layout { height: 100vh; }
.aside { background: var(--el-bg-color-overlay); border-right: 1px solid var(--el-border-color); transition: width .2s; overflow-x: hidden; }
.logo { height: 56px; line-height: 56px; text-align: center; font-weight: 700; font-size: 16px; color: var(--el-color-primary); white-space: nowrap; }
.menu { border-right: none; }
.header { display: flex; align-items: center; justify-content: space-between; border-bottom: 1px solid var(--el-border-color); }
.header .left { display: flex; align-items: center; gap: 14px; }
.fold { cursor: pointer; font-size: 18px; }
.main { background: var(--el-bg-color-page); }
</style>
