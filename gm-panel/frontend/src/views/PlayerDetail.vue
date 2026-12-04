<template>
  <div v-loading="loading" class="page">
    <el-card shadow="never" class="page-card">
      <div class="detail-header">
        <el-button :icon="ArrowLeft" @click="router.push('/players')">返回列表</el-button>
        <template v-if="player">
          <div class="title-block">
            <span class="player-name">{{ player.name }}</span>
            <span class="text-muted mono">UID {{ player.userUid }}</span>
            <el-tag v-if="player.isBanned" type="danger" effect="dark" size="small">封禁中</el-tag>
            <el-tag v-else-if="player.isOnline" type="success" effect="dark" size="small">在线</el-tag>
            <el-tag v-else type="info" size="small">离线</el-tag>
          </div>
          <span class="spacer"></span>
          <el-button :icon="Refresh" @click="reloadAll">刷新</el-button>
          <template v-if="auth.canWrite">
            <el-button v-if="player.activeBan" type="warning" :icon="Unlock" @click="unban">解封</el-button>
            <el-button v-else-if="!player.isBanned" type="danger" :icon="Lock" @click="banVisible = true">封禁</el-button>
          </template>
        </template>
      </div>

      <el-result v-if="notFound" icon="warning" title="玩家不存在" :sub-title="`没有找到 UID 为 ${userUid} 的玩家`" />

      <template v-if="player">
        <el-alert
          v-if="player.activeBan"
          type="error"
          show-icon
          :closable="false"
          class="ban-alert"
          :title="`该玩家的账号已被封禁，${player.activeBan.endAt ? `解封时间：${formatDateTime(player.activeBan.endAt)}` : '永久封禁'}`"
          :description="`原因：${player.activeBan.reason}（操作人：${player.activeBan.createdBy}，${formatDateTime(player.activeBan.createdAt)}）`"
        />
        <el-alert
          v-else-if="player.isBanned"
          type="warning"
          show-icon
          :closable="false"
          class="ban-alert"
          title="该账号的封禁标记（account.IsBlocked）已置位，但后台没有对应的生效封禁记录"
          description="这个标记不是通过 GM 后台设置的，后台无法替它解封；请在游戏服务器侧核实来源。"
        />

        <el-row :gutter="12" class="asset-row">
          <el-col v-for="asset in assets" :key="asset.key" :xs="12" :sm="12" :md="6">
            <div class="asset-card">
              <div class="asset-label">{{ asset.label }}</div>
              <div class="asset-value">{{ asset.value }}</div>
              <el-button v-if="auth.canWrite" link type="primary" :icon="Edit" @click="asset.edit()">修改</el-button>
            </div>
          </el-col>
        </el-row>

        <el-descriptions :column="descColumns" border size="small" class="base-info">
          <el-descriptions-item label="SUID"><span class="mono">{{ player.suid }}</span></el-descriptions-item>
          <el-descriptions-item label="账号 UID"><span class="mono">{{ player.accountUid }}</span></el-descriptions-item>
          <el-descriptions-item label="服务器 UID">{{ player.serverUid }}</el-descriptions-item>
          <el-descriptions-item label="经验">{{ formatNumber(player.exp) }}</el-descriptions-item>
          <el-descriptions-item label="付费钻石">
            {{ formatNumber(player.cash) }} <span class="text-muted">（只读）</span>
          </el-descriptions-item>
          <el-descriptions-item label="公会 UID">{{ player.guildUid === '0' ? '未加入' : player.guildUid }}</el-descriptions-item>
          <el-descriptions-item label="注册时间">{{ formatDateTime(player.createdAt) }}</el-descriptions-item>
          <el-descriptions-item label="最近登录">{{ formatDateTime(player.lastLoginAt) }}</el-descriptions-item>
          <el-descriptions-item label="账号创建">{{ formatDateTime(player.accountCreatedAt) }}</el-descriptions-item>
          <el-descriptions-item label="平台">{{ platformLabel(player.platform) }}</el-descriptions-item>
          <el-descriptions-item label="语言 / 国家码">{{ player.lang }} / {{ player.country }}</el-descriptions-item>
          <el-descriptions-item label="设备 ID">
            <span class="mono">{{ player.deviceId || '-' }}</span>
          </el-descriptions-item>
        </el-descriptions>
      </template>
    </el-card>

    <el-card v-if="player" shadow="never" class="page-card">
      <el-tabs v-model="activeTab" @tab-change="onTabChange">
        <!-- 角色 -->
        <el-tab-pane :label="`角色（${player.characterCount}）`" name="characters">
          <div class="toolbar">
            <span class="text-muted">已拥有 {{ characters.length }} 个角色</span>
            <span class="spacer"></span>
            <el-button v-if="auth.canWrite" type="primary" :icon="Plus" @click="openAddCharacter">添加角色</el-button>
          </div>
          <el-table v-loading="tabLoading.characters" :data="characters" size="small" max-height="520" empty-text="该玩家还没有角色">
            <el-table-column label="角色" min-width="120">
              <template #default="{ row }: { row: PlayerCharacterItem }">
                <span v-if="row.code" class="mono">{{ row.code }}</span>
                <span v-else class="text-muted">目录外</span>
                <el-icon v-if="row.favorite" color="#e6a23c" class="fav"><StarFilled /></el-icon>
              </template>
            </el-table-column>
            <el-table-column prop="tid" label="TID" width="100" sortable />
            <el-table-column prop="level" label="等级" width="90" sortable />
            <el-table-column prop="qualityValue" label="品质" width="90" sortable />
            <el-table-column label="经验" min-width="110" align="right">
              <template #default="{ row }: { row: PlayerCharacterItem }">{{ formatNumber(row.exp) }}</template>
            </el-table-column>
            <el-table-column label="好感经验" min-width="110" align="right">
              <template #default="{ row }: { row: PlayerCharacterItem }">{{ formatNumber(row.relationshipExp) }}</template>
            </el-table-column>
            <el-table-column prop="costumeId" label="时装" width="90" />
            <el-table-column prop="characterUid" label="角色 UID" min-width="170" class-name="mono" />
          </el-table>
        </el-tab-pane>

        <!-- 背包 -->
        <el-tab-pane :label="`道具背包（${player.itemCount}）`" name="items">
          <div class="toolbar">
            <el-select v-model="itemQuery.kind" placeholder="全部大类" clearable class="narrow" @change="searchItems">
              <el-option v-for="k in INVENTORY_KINDS" :key="k.value" :label="k.label" :value="k.value" />
            </el-select>
            <el-input-number
              v-model="itemQuery.tid"
              :min="1"
              :precision="0"
              :controls="false"
              placeholder="按 TID 筛选"
              class="narrow"
              @change="searchItems"
            />
            <el-button :icon="Search" @click="searchItems">查询</el-button>
            <span class="spacer"></span>
            <el-button v-if="auth.canWrite" type="primary" :icon="Plus" @click="openAddItem">添加道具</el-button>
          </div>
          <el-table v-loading="tabLoading.items" :data="items.items" size="small" empty-text="没有符合条件的背包条目">
            <el-table-column label="大类" width="110">
              <template #default="{ row }: { row: PlayerItemItem }">
                <el-tag size="small" type="info">{{ inventoryKindLabel(row.kind) }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column prop="tid" label="TID" min-width="100" />
            <el-table-column label="数量" min-width="110" align="right">
              <template #default="{ row }: { row: PlayerItemItem }">{{ formatNumber(row.amount) }}</template>
            </el-table-column>
            <el-table-column label="等级" width="80">
              <template #default="{ row }: { row: PlayerItemItem }">{{ row.kind === 'ITEM' ? '-' : row.level }}</template>
            </el-table-column>
            <el-table-column label="装备于" min-width="170">
              <template #default="{ row }: { row: PlayerItemItem }">
                <span v-if="row.equipCharUid !== '0'" class="mono">{{ row.equipCharUid }}</span>
                <span v-else class="text-muted">-</span>
              </template>
            </el-table-column>
            <el-table-column label="锁定" width="70">
              <template #default="{ row }: { row: PlayerItemItem }">{{ row.isLock ? '是' : '否' }}</template>
            </el-table-column>
            <el-table-column label="过期时间" width="170">
              <template #default="{ row }: { row: PlayerItemItem }">{{ formatDateTime(row.endAt, '永久') }}</template>
            </el-table-column>
            <el-table-column prop="itemUid" label="条目 UID" min-width="170" class-name="mono" />
          </el-table>
          <div class="table-footer">
            <el-pagination
              v-model:current-page="itemQuery.page"
              v-model:page-size="itemQuery.pageSize"
              :total="items.total"
              :page-sizes="PAGE_SIZES"
              layout="total, sizes, prev, pager, next"
              background
              size="small"
              @change="loadItems"
            />
          </div>
        </el-tab-pane>

        <!-- 关卡 -->
        <el-tab-pane :label="`关卡进度（${player.stageCount}）`" name="stages">
          <div class="toolbar">
            <el-select v-model="stageQuery.stageType" placeholder="全部关卡类型" clearable filterable @change="searchStages">
              <el-option v-for="t in STAGE_TYPES" :key="t.value" :label="t.label" :value="t.value" />
            </el-select>
          </div>
          <el-table v-loading="tabLoading.stages" :data="stages.items" size="small" empty-text="暂无关卡记录">
            <el-table-column prop="stageTid" label="关卡 TID" min-width="110" />
            <el-table-column label="类型" min-width="120">
              <template #default="{ row }: { row: PlayerStageItem }">{{ stageTypeLabel(row.stageType) }}</template>
            </el-table-column>
            <el-table-column label="通关评价" width="110">
              <template #default="{ row }: { row: PlayerStageItem }">
                <span v-if="row.clearRank > 0">{{ row.clearRank }} 星</span>
                <span v-else class="text-muted">未通关</span>
              </template>
            </el-table-column>
            <el-table-column prop="playCnt" label="挑战次数" width="100" align="right" />
            <el-table-column prop="clearCnt" label="通关次数" width="100" align="right" />
            <el-table-column label="最佳回合" width="100" align="right">
              <template #default="{ row }: { row: PlayerStageItem }">{{ row.bestTurn > 0 ? row.bestTurn : '-' }}</template>
            </el-table-column>
            <el-table-column label="更新时间" width="170">
              <template #default="{ row }: { row: PlayerStageItem }">{{ formatDateTime(row.updatedAt) }}</template>
            </el-table-column>
          </el-table>
          <div class="table-footer">
            <el-pagination
              v-model:current-page="stageQuery.page"
              v-model:page-size="stageQuery.pageSize"
              :total="stages.total"
              :page-sizes="PAGE_SIZES"
              layout="total, sizes, prev, pager, next"
              background
              size="small"
              @change="loadStages"
            />
          </div>
        </el-tab-pane>

        <!-- 抽卡 -->
        <el-tab-pane :label="`抽卡记录（${player.gachaCount}）`" name="gacha">
          <el-table v-loading="tabLoading.gacha" :data="gachaLogs.items" size="small" empty-text="暂无抽卡记录">
            <el-table-column label="时间" width="170">
              <template #default="{ row }: { row: GachaLogItem }">{{ formatDateTime(row.createdAt) }}</template>
            </el-table-column>
            <el-table-column prop="gachaTid" label="卡池 TID" width="110" />
            <el-table-column prop="rewardTid" label="获得 TID" min-width="110" />
            <el-table-column label="品质" width="150">
              <template #default="{ row }: { row: GachaLogItem }">
                <el-rate v-if="row.rewardQuality >= 1 && row.rewardQuality <= 5" :model-value="row.rewardQuality" :max="5" disabled size="small" />
                <span v-else>{{ row.rewardQuality }}</span>
              </template>
            </el-table-column>
            <el-table-column prop="pityCount" label="保底计数" width="100" align="right" />
          </el-table>
          <div class="table-footer">
            <el-pagination
              v-model:current-page="gachaQuery.page"
              v-model:page-size="gachaQuery.pageSize"
              :total="gachaLogs.total"
              :page-sizes="PAGE_SIZES"
              layout="total, sizes, prev, pager, next"
              background
              size="small"
              @change="loadGacha"
            />
          </div>
        </el-tab-pane>

        <!-- 邮箱 -->
        <el-tab-pane :label="`邮箱（${player.mailCount}）`" name="mails">
          <el-table v-loading="tabLoading.mails" :data="mails.items" size="small" empty-text="邮箱为空">
            <el-table-column label="收到时间" width="170">
              <template #default="{ row }: { row: PlayerMailItem }">{{ formatDateTime(row.createdAt) }}</template>
            </el-table-column>
            <el-table-column prop="title" label="标题" min-width="180" show-overflow-tooltip />
            <el-table-column prop="message" label="内容" min-width="220" show-overflow-tooltip />
            <el-table-column label="附件" min-width="200" show-overflow-tooltip>
              <template #default="{ row }: { row: PlayerMailItem }">
                <span v-if="row.rewards.length">{{ row.rewards.map((r) => `道具[${r.itemTid}] ×${formatNumber(r.amount)}`).join('，') }}</span>
                <span v-else class="text-muted">无</span>
              </template>
            </el-table-column>
            <el-table-column label="状态" width="130">
              <template #default="{ row }: { row: PlayerMailItem }">
                <el-tag v-if="row.isDelete" type="info" size="small">已删除</el-tag>
                <el-tag v-else :type="row.isRead ? 'success' : 'warning'" size="small">{{ row.isRead ? '已读' : '未读' }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column label="过期时间" width="170">
              <template #default="{ row }: { row: PlayerMailItem }">{{ formatDateTime(row.expireAt) }}</template>
            </el-table-column>
          </el-table>
          <div class="table-footer">
            <el-pagination
              v-model:current-page="mailQuery.page"
              v-model:page-size="mailQuery.pageSize"
              :total="mails.total"
              :page-sizes="PAGE_SIZES"
              layout="total, sizes, prev, pager, next"
              background
              size="small"
              @change="loadMails"
            />
          </div>
        </el-tab-pane>

        <!-- 封禁记录 -->
        <el-tab-pane label="封禁记录" name="bans">
          <el-table v-loading="tabLoading.bans" :data="bans" size="small" empty-text="该玩家的账号没有封禁记录">
            <el-table-column label="状态" width="100">
              <template #default="{ row }: { row: BanItem }">
                <el-tag :type="BAN_STATUS[row.status].type" size="small">{{ BAN_STATUS[row.status].label }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column prop="reason" label="原因" min-width="200" show-overflow-tooltip />
            <el-table-column label="开始时间" width="170">
              <template #default="{ row }: { row: BanItem }">{{ formatDateTime(row.startAt) }}</template>
            </el-table-column>
            <el-table-column label="结束时间" width="170">
              <template #default="{ row }: { row: BanItem }">{{ formatDateTime(row.endAt, '永久') }}</template>
            </el-table-column>
            <el-table-column prop="createdBy" label="操作人" width="120" />
            <el-table-column label="解封信息" min-width="220" show-overflow-tooltip>
              <template #default="{ row }: { row: BanItem }">
                <span v-if="row.liftedAt">{{ row.liftedBy }} 于 {{ formatDateTime(row.liftedAt) }}：{{ row.liftReason || '-' }}</span>
                <span v-else class="text-muted">-</span>
              </template>
            </el-table-column>
          </el-table>
        </el-tab-pane>
      </el-tabs>
    </el-card>

    <!-- 修改货币 -->
    <el-dialog v-model="currencyDialog.visible" :title="`修改${currencyLabel}`" width="460px" :close-on-click-modal="false">
      <el-form ref="currencyFormRef" :model="currencyDialog" :rules="currencyRules" label-width="90px">
        <el-form-item label="当前数量">{{ formatNumber(currentCurrencyValue) }}</el-form-item>
        <el-form-item label="操作">
          <el-radio-group v-model="currencyDialog.sign">
            <el-radio-button :value="1">增加</el-radio-button>
            <el-radio-button :value="-1">扣除</el-radio-button>
          </el-radio-group>
        </el-form-item>
        <el-form-item label="数量" prop="amount">
          <el-input-number v-model="currencyDialog.amount" :min="1" :max="currencyMax" :precision="0" :step="100" style="width: 100%" />
        </el-form-item>
        <el-form-item label="修改后">
          <span :class="{ 'text-danger': currencyInvalid }">{{ formatNumber(currencyAfter) }}</span>
          <span v-if="currencyAfter < 0" class="text-danger">（余额不足，无法扣除）</span>
          <span v-else-if="currencyAfter > currencyMax" class="text-danger">（超过上限 {{ formatNumber(currencyMax) }}）</span>
        </el-form-item>
        <el-form-item label="原因" prop="reason">
          <el-input v-model="currencyDialog.reason" type="textarea" :rows="2" maxlength="200" show-word-limit placeholder="请填写操作原因（会写入操作日志）" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="currencyDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" :disabled="currencyInvalid" @click="submitCurrency">确认</el-button>
      </template>
    </el-dialog>

    <!-- 修改等级 -->
    <el-dialog v-model="levelDialog.visible" title="修改玩家等级" width="420px" :close-on-click-modal="false">
      <el-form ref="levelFormRef" :model="levelDialog" :rules="levelRules" label-width="90px">
        <el-form-item label="当前等级">{{ player?.level }}</el-form-item>
        <el-form-item label="新等级" prop="level">
          <el-input-number v-model="levelDialog.level" :min="1" :max="999" :precision="0" style="width: 100%" />
        </el-form-item>
        <el-form-item label="原因" prop="reason">
          <el-input v-model="levelDialog.reason" type="textarea" :rows="2" maxlength="200" show-word-limit placeholder="请填写操作原因" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="levelDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" @click="submitLevel">确认</el-button>
      </template>
    </el-dialog>

    <!-- 添加角色 -->
    <el-dialog v-model="characterDialog.visible" title="添加角色" width="480px" :close-on-click-modal="false">
      <el-form ref="characterFormRef" :model="characterDialog" :rules="characterRules" label-width="90px">
        <el-form-item label="角色" prop="tid">
          <el-select
            v-model="characterDialog.tid"
            filterable
            allow-create
            default-first-option
            placeholder="选择角色，或直接输入 TID"
            style="width: 100%"
          >
            <el-option
              v-for="c in catalog"
              :key="c.tid"
              :label="`${c.code}（TID ${c.tid}）`"
              :value="c.tid"
              :disabled="ownedTids.has(c.tid)"
            />
          </el-select>
          <div class="text-muted form-tip">
            目录取自客户端资源里的 {{ catalog.length }} 个 PC#### 编号（灰色为已拥有），并假定 TID 等于编号中的数字；
            实际 TID 以 TCharacter 表为准，可直接输入任意 TID。
          </div>
        </el-form-item>
        <el-form-item label="初始等级" prop="level">
          <el-input-number v-model="characterDialog.level" :min="1" :max="999" :precision="0" style="width: 100%" />
        </el-form-item>
        <el-form-item label="原因" prop="reason">
          <el-input v-model="characterDialog.reason" type="textarea" :rows="2" maxlength="200" show-word-limit placeholder="请填写操作原因" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="characterDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" @click="submitCharacter">确认添加</el-button>
      </template>
    </el-dialog>

    <!-- 添加道具 -->
    <el-dialog v-model="itemDialog.visible" title="添加道具" width="460px" :close-on-click-modal="false">
      <el-form ref="itemFormRef" :model="itemDialog" :rules="itemRules" label-width="90px">
        <el-form-item label="道具 TID" prop="tid">
          <el-input-number v-model="itemDialog.tid" :min="1" :max="2147483647" :precision="0" :controls="false" placeholder="TItem 表中的 ID" style="width: 100%" />
        </el-form-item>
        <el-form-item label="数量" prop="amount">
          <el-input-number v-model="itemDialog.amount" :min="1" :max="999999999" :precision="0" style="width: 100%" />
          <div class="text-muted form-tip">添加的是普通道具（ITEM）。玩家已有同 TID 的道具时叠加数量。</div>
        </el-form-item>
        <el-form-item label="原因" prop="reason">
          <el-input v-model="itemDialog.reason" type="textarea" :rows="2" maxlength="200" show-word-limit placeholder="请填写操作原因" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="itemDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="submitting" @click="submitItem">确认添加</el-button>
      </template>
    </el-dialog>

    <BanDialog v-model="banVisible" :user-uid="userUid" :player-name="player?.name" @success="reloadAll" />
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage, ElMessageBox, type FormInstance, type FormRules } from 'element-plus'
import { ArrowLeft, Edit, Lock, Plus, Refresh, Search, StarFilled, Unlock } from '@element-plus/icons-vue'
import BanDialog from '@/components/BanDialog.vue'
import { listPlayerBans, unbanPlayer } from '@/api/bans'
import { listCharacterCatalog } from '@/api/gameConfig'
import { ApiError } from '@/api/http'
import {
  addPlayerCharacter,
  addPlayerItem,
  fetchPlayer,
  listPlayerCharacters,
  listPlayerGachaLogs,
  listPlayerItems,
  listPlayerMails,
  listPlayerStages,
  modifyCurrency,
  setPlayerLevel,
} from '@/api/players'
import type {
  BanItem,
  CharacterCatalogItem,
  CurrencyType,
  GachaLogItem,
  Paged,
  PlayerCharacterItem,
  PlayerDetail,
  PlayerItemItem,
  PlayerMailItem,
  PlayerStageItem,
} from '@/api/types'
import { useAppStore } from '@/stores/app'
import { useAuthStore } from '@/stores/auth'
import { INVENTORY_KINDS, PAGE_SIZES, STAGE_TYPES, inventoryKindLabel, platformLabel, stageTypeLabel } from '@/utils/constants'
import { formatDateTime, formatNumber } from '@/utils/format'

type TabName = 'characters' | 'items' | 'stages' | 'gacha' | 'mails' | 'bans'

const props = defineProps<{ userUid: string }>()

const app = useAppStore()
const auth = useAuthStore()
const router = useRouter()

const BAN_STATUS: Record<BanItem['status'], { label: string; type: 'danger' | 'info' | 'success' }> = {
  Active: { label: '封禁中', type: 'danger' },
  Expired: { label: '已到期', type: 'info' },
  Lifted: { label: '已解封', type: 'success' },
}

const CURRENCY_LABELS: Record<CurrencyType, string> = { Gold: '金币', Gem: '钻石', Stamina: '体力' }
/** 与后端 PlayerController 的上限一致 */
const CURRENCY_MAX: Record<CurrencyType, number> = { Gold: 999_999_999_999, Gem: 999_999_999_999, Stamina: 99_999 }

const loading = ref(false)
const notFound = ref(false)
const submitting = ref(false)
const player = ref<PlayerDetail | null>(null)

const activeTab = ref<TabName>('characters')
const loadedTabs = new Set<TabName>()
const tabLoading = reactive<Record<TabName, boolean>>({
  characters: false,
  items: false,
  stages: false,
  gacha: false,
  mails: false,
  bans: false,
})

const emptyPage = <T,>(): Paged<T> => ({ items: [], total: 0 })

const characters = ref<PlayerCharacterItem[]>([])
const items = ref<Paged<PlayerItemItem>>(emptyPage())
const stages = ref<Paged<PlayerStageItem>>(emptyPage())
const gachaLogs = ref<Paged<GachaLogItem>>(emptyPage())
const mails = ref<Paged<PlayerMailItem>>(emptyPage())
const bans = ref<BanItem[]>([])
const catalog = ref<CharacterCatalogItem[]>([])

const itemQuery = reactive<{ page: number; pageSize: number; kind: string; tid: number | undefined }>({
  page: 1,
  pageSize: 20,
  kind: '',
  tid: undefined,
})
const stageQuery = reactive<{ page: number; pageSize: number; stageType: number | undefined }>({
  page: 1,
  pageSize: 20,
  stageType: undefined,
})
const gachaQuery = reactive({ page: 1, pageSize: 20 })
const mailQuery = reactive({ page: 1, pageSize: 20 })

const banVisible = ref(false)

const descColumns = computed(() => (app.isMobile ? 1 : 3))
const ownedTids = computed(() => new Set(characters.value.map((c) => c.tid)))

const assets = computed(() => {
  const p = player.value
  if (!p) return []
  return [
    { key: 'level', label: '等级', value: `Lv.${p.level}`, edit: openLevel },
    { key: 'gold', label: '金币', value: formatNumber(p.gold), edit: () => openCurrency('Gold') },
    { key: 'diamond', label: '钻石', value: formatNumber(p.diamond), edit: () => openCurrency('Gem') },
    { key: 'stamina', label: '体力', value: `${formatNumber(p.curStamina)} / ${p.maxStamina}`, edit: () => openCurrency('Stamina') },
  ]
})

// ---------- 数据加载 ----------
async function loadPlayer(): Promise<void> {
  loading.value = true
  notFound.value = false
  try {
    player.value = await fetchPlayer(props.userUid)
  } catch (error) {
    player.value = null
    notFound.value = error instanceof ApiError && error.status === 404
  } finally {
    loading.value = false
  }
}

async function withTabLoading(tab: TabName, action: () => Promise<void>): Promise<void> {
  tabLoading[tab] = true
  try {
    await action()
    loadedTabs.add(tab)
  } catch {
    // 错误提示已由 http 层给出；该标签页下次切换时会重新加载
    loadedTabs.delete(tab)
  } finally {
    tabLoading[tab] = false
  }
}

const loadCharacters = () =>
  withTabLoading('characters', async () => {
    characters.value = await listPlayerCharacters(props.userUid)
  })

const loadItems = () =>
  withTabLoading('items', async () => {
    items.value = await listPlayerItems(props.userUid, {
      page: itemQuery.page,
      pageSize: itemQuery.pageSize,
      kind: itemQuery.kind || undefined,
      tid: itemQuery.tid ?? undefined,
    })
  })

const loadStages = () =>
  withTabLoading('stages', async () => {
    stages.value = await listPlayerStages(props.userUid, {
      page: stageQuery.page,
      pageSize: stageQuery.pageSize,
      stageType: stageQuery.stageType ?? undefined,
    })
  })

const loadGacha = () =>
  withTabLoading('gacha', async () => {
    gachaLogs.value = await listPlayerGachaLogs(props.userUid, { ...gachaQuery })
  })

const loadMails = () =>
  withTabLoading('mails', async () => {
    mails.value = await listPlayerMails(props.userUid, { ...mailQuery })
  })

const loadBans = () =>
  withTabLoading('bans', async () => {
    bans.value = await listPlayerBans(props.userUid)
  })

const tabLoaders: Record<TabName, () => Promise<void>> = {
  characters: loadCharacters,
  items: loadItems,
  stages: loadStages,
  gacha: loadGacha,
  mails: loadMails,
  bans: loadBans,
}

function onTabChange(name: string | number): void {
  const tab = name as TabName
  if (!loadedTabs.has(tab)) void tabLoaders[tab]()
}

function searchItems(): void {
  itemQuery.page = 1
  void loadItems()
}

function searchStages(): void {
  stageQuery.page = 1
  void loadStages()
}

async function reloadAll(): Promise<void> {
  loadedTabs.clear()
  await loadPlayer()
  if (player.value) await tabLoaders[activeTab.value]()
}

// ---------- 货币 ----------
const currencyFormRef = ref<FormInstance>()
const currencyDialog = reactive({ visible: false, type: 'Gold' as CurrencyType, sign: 1, amount: 1000, reason: '' })
const currencyLabel = computed(() => CURRENCY_LABELS[currencyDialog.type])
const currencyMax = computed(() => CURRENCY_MAX[currencyDialog.type])
const currentCurrencyValue = computed(() => {
  const p = player.value
  if (!p) return 0
  return currencyDialog.type === 'Gold' ? p.gold : currencyDialog.type === 'Gem' ? p.diamond : p.curStamina
})
const currencyAfter = computed(() => currentCurrencyValue.value + currencyDialog.sign * (currencyDialog.amount || 0))
const currencyInvalid = computed(() => currencyAfter.value < 0 || currencyAfter.value > currencyMax.value)

const reasonRule = { required: true, whitespace: true, message: '请填写操作原因', trigger: 'blur' }
const levelRules: FormRules = {
  level: [{ required: true, message: '请输入等级', trigger: 'blur' }],
  reason: [reasonRule],
}
const currencyRules: FormRules = {
  amount: [{ required: true, message: '请输入数量', trigger: 'blur' }],
  reason: [reasonRule],
}

function openCurrency(type: CurrencyType): void {
  currencyDialog.type = type
  currencyDialog.sign = 1
  currencyDialog.amount = type === 'Stamina' ? 100 : 1000
  currencyDialog.reason = ''
  currencyDialog.visible = true
  currencyFormRef.value?.clearValidate()
}

async function validate(form: FormInstance | undefined): Promise<boolean> {
  if (!form) return false
  return form.validate().catch(() => false)
}

async function submitCurrency(): Promise<void> {
  if (!(await validate(currencyFormRef.value))) return
  submitting.value = true
  try {
    const result = await modifyCurrency(props.userUid, {
      type: currencyDialog.type,
      amount: currencyDialog.sign * currencyDialog.amount,
      reason: currencyDialog.reason.trim(),
    })
    ElMessage.success(`${currencyLabel.value}已修改：${formatNumber(result.before)} → ${formatNumber(result.after)}`)
    currencyDialog.visible = false
    await loadPlayer()
  } catch {
    // 错误提示已由 http 层给出，保留弹窗便于调整后重试
  } finally {
    submitting.value = false
  }
}

// ---------- 等级 ----------
const levelFormRef = ref<FormInstance>()
const levelDialog = reactive({ visible: false, level: 1, reason: '' })

function openLevel(): void {
  levelDialog.level = player.value?.level ?? 1
  levelDialog.reason = ''
  levelDialog.visible = true
  levelFormRef.value?.clearValidate()
}

async function submitLevel(): Promise<void> {
  if (!(await validate(levelFormRef.value))) return
  if (levelDialog.level === player.value?.level) {
    ElMessage.warning('新等级与当前等级相同')
    return
  }
  submitting.value = true
  try {
    await setPlayerLevel(props.userUid, { level: levelDialog.level, reason: levelDialog.reason.trim() })
    ElMessage.success('等级已修改')
    levelDialog.visible = false
    await loadPlayer()
  } catch {
    // 错误提示已由 http 层给出
  } finally {
    submitting.value = false
  }
}

// ---------- 添加角色 ----------
const characterFormRef = ref<FormInstance>()
const characterDialog = reactive<{ visible: boolean; tid: number | string | undefined; level: number; reason: string }>({
  visible: false,
  tid: undefined,
  level: 1,
  reason: '',
})

/** 下拉选中的是数字 TID；手动输入（allow-create）得到的是字符串 */
function parseTid(value: number | string | undefined): number {
  if (value === undefined || value === '') return 0
  const n = typeof value === 'number' ? value : Number(value.trim())
  return Number.isInteger(n) && n > 0 && n <= 2147483647 ? n : 0
}

const characterRules: FormRules = {
  tid: [
    {
      validator: (_rule, value: number | string | undefined, callback) => {
        const tid = parseTid(value)
        if (!tid) callback(new Error('请选择角色或输入有效的 TID（正整数）'))
        else if (ownedTids.value.has(tid)) callback(new Error('该玩家已拥有此角色'))
        else callback()
      },
      trigger: 'change',
    },
  ],
  level: [{ required: true, message: '请输入等级', trigger: 'blur' }],
  reason: [reasonRule],
}

async function openAddCharacter(): Promise<void> {
  characterDialog.tid = undefined
  characterDialog.level = 1
  characterDialog.reason = ''
  characterDialog.visible = true
  characterFormRef.value?.clearValidate()
  if (catalog.value.length === 0) {
    try {
      catalog.value = await listCharacterCatalog()
    } catch {
      // 目录加载失败（已有错误提示）不影响手动输入 TID
    }
  }
}

async function submitCharacter(): Promise<void> {
  if (!(await validate(characterFormRef.value))) return
  submitting.value = true
  try {
    const added = await addPlayerCharacter(props.userUid, {
      tid: parseTid(characterDialog.tid),
      level: characterDialog.level,
      reason: characterDialog.reason.trim(),
    })
    ElMessage.success(`已添加角色 ${added.code ?? `TID ${added.tid}`}`)
    characterDialog.visible = false
    await Promise.all([loadPlayer(), loadCharacters()])
  } catch {
    // 错误提示已由 http 层给出
  } finally {
    submitting.value = false
  }
}

// ---------- 添加道具 ----------
const itemFormRef = ref<FormInstance>()
const itemDialog = reactive<{ visible: boolean; tid: number | undefined; amount: number; reason: string }>({
  visible: false,
  tid: undefined,
  amount: 1,
  reason: '',
})
const itemRules: FormRules = {
  tid: [{ required: true, message: '请输入道具 TID', trigger: 'blur' }],
  amount: [{ required: true, message: '请输入数量', trigger: 'blur' }],
  reason: [reasonRule],
}

function openAddItem(): void {
  itemDialog.tid = undefined
  itemDialog.amount = 1
  itemDialog.reason = ''
  itemDialog.visible = true
  itemFormRef.value?.clearValidate()
}

async function submitItem(): Promise<void> {
  if (!(await validate(itemFormRef.value)) || itemDialog.tid === undefined) return
  submitting.value = true
  try {
    const result = await addPlayerItem(props.userUid, {
      tid: itemDialog.tid,
      amount: itemDialog.amount,
      reason: itemDialog.reason.trim(),
    })
    ElMessage.success(`已添加道具 ${result.tid}，当前数量 ${formatNumber(result.amount)}`)
    itemDialog.visible = false
    await Promise.all([loadPlayer(), loadItems()])
  } catch {
    // 错误提示已由 http 层给出
  } finally {
    submitting.value = false
  }
}

// ---------- 解封 ----------
async function unban(): Promise<void> {
  const ban = player.value?.activeBan
  if (!ban) return
  let reason: string
  try {
    const result = await ElMessageBox.prompt('请填写解封原因', '解除封禁', {
      inputPattern: /\S/,
      inputErrorMessage: '解封原因不能为空',
      confirmButtonText: '确认解封',
      type: 'warning',
    })
    reason = result.value.trim()
  } catch {
    return // 用户取消
  }
  try {
    await unbanPlayer(ban.id, reason)
    ElMessage.success('已解除封禁')
    await reloadAll()
  } catch {
    // 错误提示已由 http 层给出
  }
}

watch(
  () => props.userUid,
  () => {
    activeTab.value = 'characters'
    void reloadAll()
  },
)

onMounted(reloadAll)
</script>

<style scoped>
.detail-header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 12px;
}

.detail-header .spacer {
  flex: 1;
}

.title-block {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 10px;
}

.player-name {
  font-size: 18px;
  font-weight: 600;
}

.ban-alert {
  margin-top: 16px;
}

.asset-row {
  margin-top: 16px;
}

.asset-card {
  padding: 14px 16px;
  margin-bottom: 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  background: var(--el-bg-color-overlay);
}

.asset-label {
  font-size: 13px;
  color: var(--el-text-color-secondary);
}

.asset-value {
  margin: 4px 0;
  font-size: 22px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.base-info {
  margin-top: 4px;
}

.toolbar .narrow {
  width: 160px;
}

.fav {
  margin-left: 6px;
  vertical-align: -2px;
}

.form-tip {
  font-size: 12px;
  line-height: 1.5;
  margin-top: 4px;
}
</style>
