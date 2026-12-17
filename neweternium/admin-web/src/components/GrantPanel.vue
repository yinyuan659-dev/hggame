<template>
  <el-tabs v-model="mode">
    <el-tab-pane label="在线邮件(推荐)" name="mail">
      <el-alert type="info" :closable="false" show-icon class="tip"
                title="走游戏 popMessages 通道:玩家在线约 10 秒内收到邮件,打开邮箱领取后到账,无需下线;账本由客户端记录。" />
      <el-form label-width="80px" style="max-width:520px">
        <el-form-item label="宝石"><el-input-number v-model="mail.gems" :min="1" :max="100000" :step="100" /></el-form-item>
        <el-form-item label="标题"><el-input v-model="mail.subject" maxlength="60" show-word-limit /></el-form-item>
        <el-form-item label="内容"><el-input v-model="mail.message" type="textarea" :rows="2" maxlength="300" show-word-limit /></el-form-item>
        <el-form-item><el-button type="primary" :loading="busy" @click="sendMail">发送邮件</el-button></el-form-item>
      </el-form>
    </el-tab-pane>
    <el-tab-pane label="离线发放" name="offline">
      <el-alert :type="detail.online ? 'warning' : 'info'" :closable="false" show-icon class="tip"
                :title="detail.online ? '玩家当前在线:直接改存档会被客户端下次上传覆盖。请让玩家彻底退出游戏后再发放。' : '直接修改存档(同时更新账本),玩家重新登录后生效。'" />
      <el-form label-width="80px" style="max-width:520px">
        <el-form-item label="宝石"><el-input-number v-model="off.gems" :min="0" :max="1000000" :step="100" /></el-form-item>
        <el-form-item label="金币"><el-input-number v-model="off.gold" :min="0" :max="100000000" :step="1000" /></el-form-item>
        <el-form-item label="强制"><el-checkbox v-model="off.force">玩家已退出但仍显示在线时勾选</el-checkbox></el-form-item>
        <el-form-item><el-button type="warning" :loading="busy" @click="sendOffline">离线发放</el-button></el-form-item>
      </el-form>
    </el-tab-pane>
  </el-tabs>
</template>

<script setup>
import { ref, reactive } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { api } from '../api'

const props = defineProps({ detail: { type: Object, required: true } })
const emit = defineEmits(['done'])
const mode = ref('mail')
const busy = ref(false)
const mail = reactive({ gems: 100, subject: 'GM 奖励', message: '来自管理员的奖励,请领取。' })
const off = reactive({ gems: 0, gold: 0, force: false })

async function confirm(text) {
  try { await ElMessageBox.confirm(text, '确认发放', { type: 'warning' }); return true } catch { return false }
}
async function sendMail() {
  if (!(await confirm(`给 ${props.detail.uuid} 发送 ${mail.gems} 宝石邮件?`))) return
  busy.value = true
  const r = await api.mail({ uuid: props.detail.uuid, ...mail })
  busy.value = false
  r.ok ? ElMessage.success(r.msg) : ElMessage.error(r.msg)
  if (r.ok) emit('done')
}
async function sendOffline() {
  if (!off.gems && !off.gold) return ElMessage.warning('宝石和金币至少填一个')
  if (!(await confirm(`给 ${props.detail.uuid} 离线发放 宝石 ${off.gems}、金币 ${off.gold}?`))) return
  busy.value = true
  const r = await api.grant({ uuid: props.detail.uuid, ...off })
  busy.value = false
  r.ok ? ElMessage.success(r.msg) : ElMessage.error(r.msg)
  if (r.ok) { off.gems = 0; off.gold = 0; off.force = false; emit('done') }
}
</script>

<style scoped>
.tip { margin-bottom: 16px; }
</style>
