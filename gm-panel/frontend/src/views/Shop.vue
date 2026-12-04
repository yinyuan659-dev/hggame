<template>
  <div class="page">
    <el-card shadow="never" class="page-card">
      <div class="toolbar">
        <el-input v-model.trim="query.keyword" placeholder="搜索商品名称 / 商品 ID" clearable :prefix-icon="Search" @keyup.enter="search" @clear="search" />
        <el-select v-model="query.shopId" placeholder="全部商店" clearable filterable @change="search">
          <el-option v-for="id in shopIds" :key="id" :label="`商店 ${id}`" :value="id" />
        </el-select>
        <el-select v-model="query.status" placeholder="全部状态" clearable @change="search">
          <el-option label="上架中" value="on" />
          <el-option label="已下架" value="off" />
        </el-select>
        <el-button type="primary" :icon="Search" @click="search">查询</el-button>
        <span class="spacer"></span>
        <el-button v-if="auth.canWrite" type="primary" :icon="Plus" @click="openEdit()">新增商品</el-button>
      </div>

      <el-table v-loading="loading" :data="rows" empty-text="还没有商店商品">
        <el-table-column prop="productId" label="商品 ID" width="100" />
        <el-table-column prop="shopId" label="商店" width="90" />
        <el-table-column prop="name" label="商品名称" min-width="160" show-overflow-tooltip />
        <el-table-column label="类型" width="100">
          <template #default="{ row }: { row: ShopProductItem }">{{ optionLabel(PRODUCT_TYPES, row.productType) }}</template>
        </el-table-column>
        <el-table-column label="内容" min-width="150">
          <template #default="{ row }: { row: ShopProductItem }">
            <span class="mono">{{ row.rewardId }}</span> × {{ formatNumber(row.rewardCount) }}
            <el-tag v-if="row.isBonus && row.bonusAmount > 0" size="small" type="success" class="tag">赠 {{ formatNumber(row.bonusAmount) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="价格" min-width="170">
          <template #default="{ row }: { row: ShopProductItem }">
            <template v-if="row.priceItemCount > 0">
              <span :class="{ 'old-price': row.isDiscount }">{{ formatNumber(row.priceItemCount) }}</span>
              <span v-if="row.isDiscount" class="text-danger"> {{ formatNumber(discountedPrice(row)) }}</span>
              <span class="text-muted"> （货币 {{ row.priceItemId }}）</span>
              <el-tag v-if="row.isDiscount" size="small" type="danger" class="tag">-{{ row.discountRate }}%</el-tag>
            </template>
            <el-tag v-else size="small" type="success">免费</el-tag>
          </template>
        </el-table-column>
        <el-table-column label="限购" width="90">
          <template #default="{ row }: { row: ShopProductItem }">{{ row.productCount > 0 ? row.productCount : '不限' }}</template>
        </el-table-column>
        <el-table-column label="销售期" min-width="200">
          <template #default="{ row }: { row: ShopProductItem }">
            <span v-if="!row.startDate && !row.endDate" class="text-muted">长期</span>
            <span v-else>{{ formatDate(row.startDate, '不限') }} ~ {{ formatDate(row.endDate, '不限') }}</span>
          </template>
        </el-table-column>
        <el-table-column prop="displayOrder" label="排序" width="70" />
        <el-table-column label="状态" width="150">
          <template #default="{ row }: { row: ShopProductItem }">
            <el-switch
              v-if="auth.canWrite"
              :model-value="row.enablePurchase"
              :loading="togglingId === row.productId"
              inline-prompt
              active-text="上架"
              inactive-text="下架"
              @change="(v: string | number | boolean) => toggle(row, v === true)"
            />
            <el-tag v-else :type="row.enablePurchase ? 'success' : 'info'" size="small">{{ row.enablePurchase ? '上架' : '下架' }}</el-tag>
            <el-tag v-if="row.isSoldOut" size="small" type="warning" class="tag">售罄</el-tag>
          </template>
        </el-table-column>
        <el-table-column v-if="auth.canWrite" label="操作" width="120" fixed="right">
          <template #default="{ row }: { row: ShopProductItem }">
            <el-button link type="primary" @click="openEdit(row)">编辑</el-button>
            <el-button link type="danger" @click="remove(row)">删除</el-button>
          </template>
        </el-table-column>
      </el-table>

      <div class="table-footer">
        <el-pagination
          v-model:current-page="query.page"
          v-model:page-size="query.pageSize"
          :total="total"
          :page-sizes="PAGE_SIZES"
          layout="total, sizes, prev, pager, next, jumper"
          background
          @change="load"
        />
      </div>
    </el-card>

    <el-dialog v-model="dialog.visible" :title="dialog.isEdit ? `编辑商品 ${dialog.form.productId}` : '新增商品'" width="720px" :close-on-click-modal="false">
      <el-form ref="formRef" :model="dialog.form" :rules="rules" label-width="100px">
        <el-row :gutter="16">
          <el-col :xs="24" :sm="12">
            <el-form-item label="商品 ID" prop="productId">
              <el-input-number v-model="dialog.form.productId" :min="0" :max="2147483647" :precision="0" :controls="false" :disabled="dialog.isEdit" style="width: 100%" />
              <div v-if="!dialog.isEdit" class="text-muted form-tip">填 0 则自动分配</div>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="所属商店" prop="shopId">
              <el-input-number v-model="dialog.form.shopId" :min="1" :max="2147483647" :precision="0" :controls="false" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="商品名称" prop="name">
              <el-input v-model="dialog.form.name" maxlength="60" show-word-limit />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="商品类型" prop="productType">
              <el-select v-model="dialog.form.productType" style="width: 100%">
                <el-option v-for="t in PRODUCT_TYPES" :key="t.value" :label="t.label" :value="t.value" />
              </el-select>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item :label="rewardIdLabel" prop="rewardId">
              <el-input-number v-model="dialog.form.rewardId" :min="1" :max="2147483647" :precision="0" :controls="false" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="获得数量" prop="rewardCount">
              <el-input-number v-model="dialog.form.rewardCount" :min="1" :max="999999999" :precision="0" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="货币道具 ID" prop="priceItemId">
              <el-input-number v-model="dialog.form.priceItemId" :min="0" :max="2147483647" :precision="0" :controls="false" style="width: 100%" />
              <div class="text-muted form-tip">用于购买的游戏内货币的道具 TID；免费商品填 0</div>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="价格" prop="priceItemCount">
              <el-input-number v-model="dialog.form.priceItemCount" :min="0" :max="999999999" :precision="0" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="限购次数" prop="productCount">
              <el-input-number v-model="dialog.form.productCount" :min="0" :max="999999" :precision="0" style="width: 100%" />
              <div class="text-muted form-tip">0 表示不限购</div>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="显示排序" prop="displayOrder">
              <el-input-number v-model="dialog.form.displayOrder" :min="0" :max="999999" :precision="0" style="width: 100%" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="折扣">
              <el-switch v-model="dialog.form.isDiscount" />
              <el-input-number
                v-model="dialog.form.discountRate"
                :min="1"
                :max="99"
                :precision="0"
                :disabled="!dialog.form.isDiscount"
                class="inline-number"
              />
              <span class="text-muted">% off</span>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="额外赠送">
              <el-switch v-model="dialog.form.isBonus" />
              <el-input-number
                v-model="dialog.form.bonusAmount"
                :min="0"
                :max="999999999"
                :precision="0"
                :disabled="!dialog.form.isBonus"
                class="inline-number"
              />
            </el-form-item>
          </el-col>
          <el-col :span="24">
            <el-form-item label="销售期" prop="period">
              <el-date-picker
                v-model="dialog.period"
                type="datetimerange"
                start-placeholder="开始时间"
                end-placeholder="结束时间"
                range-separator="至"
                style="width: 100%"
              />
              <div class="text-muted form-tip">不填表示长期销售</div>
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="上架">
              <el-switch v-model="dialog.form.enablePurchase" />
            </el-form-item>
          </el-col>
          <el-col :xs="24" :sm="12">
            <el-form-item label="标记售罄">
              <el-switch v-model="dialog.form.isSoldOut" />
            </el-form-item>
          </el-col>
        </el-row>
      </el-form>
      <template #footer>
        <el-button @click="dialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="saving" @click="submit">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { ElMessage, ElMessageBox, type FormInstance, type FormRules } from 'element-plus'
import { Plus, Search } from '@element-plus/icons-vue'
import {
  createProduct,
  deleteProduct,
  listProducts,
  listShopIds,
  setProductEnabled,
  updateProduct,
  type ShopQuery,
} from '@/api/shop'
import type { ShopProductInput, ShopProductItem } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { PAGE_SIZES, PRODUCT_TYPES, optionLabel } from '@/utils/constants'
import { formatDate, formatNumber, toIso } from '@/utils/format'

const auth = useAuthStore()

const loading = ref(false)
const saving = ref(false)
const togglingId = ref<number | null>(null)
const rows = ref<ShopProductItem[]>([])
const total = ref(0)
const shopIds = ref<number[]>([])
const query = reactive<ShopQuery>({ keyword: '', shopId: undefined, status: '', page: 1, pageSize: 20 })

function emptyForm(): ShopProductInput {
  return {
    productId: 0,
    shopId: 1,
    name: '',
    productType: 'ITEM',
    rewardId: 1,
    rewardCount: 1,
    priceItemId: 0,
    priceItemCount: 0,
    productCount: 0,
    isSoldOut: false,
    isDiscount: false,
    discountRate: 10,
    startDate: null,
    endDate: null,
    isBonus: false,
    bonusAmount: 0,
    displayOrder: 0,
    enablePurchase: true,
  }
}

const formRef = ref<FormInstance>()
const dialog = reactive<{ visible: boolean; isEdit: boolean; form: ShopProductInput; period: [Date, Date] | null }>({
  visible: false,
  isEdit: false,
  form: emptyForm(),
  period: null,
})

const rewardIdLabel = computed(() => {
  switch (dialog.form.productType) {
    case 'REWARD':
      return '奖励组 ID'
    case 'CHARACTERCOSTUME':
      return '时装 ID'
    default:
      return '道具 TID'
  }
})

const rules: FormRules = {
  shopId: [{ required: true, message: '请输入商店 ID', trigger: 'blur' }],
  name: [{ required: true, whitespace: true, message: '请输入商品名称', trigger: 'blur' }],
  productType: [{ required: true, message: '请选择商品类型', trigger: 'change' }],
  rewardId: [{ required: true, message: '请输入内容 ID', trigger: 'blur' }],
  rewardCount: [{ required: true, message: '请输入获得数量', trigger: 'blur' }],
  priceItemId: [
    {
      validator: (_rule, value: number | undefined, callback) => {
        if (dialog.form.priceItemCount > 0 && !(value && value > 0)) callback(new Error('有价格的商品必须填写货币道具 ID'))
        else callback()
      },
      trigger: 'blur',
    },
  ],
  period: [
    {
      validator: (_rule, _value, callback) => {
        const p = dialog.period
        if (p && p[1].getTime() <= p[0].getTime()) callback(new Error('结束时间必须晚于开始时间'))
        else callback()
      },
      trigger: 'change',
    },
  ],
}

function discountedPrice(row: ShopProductItem): number {
  return Math.floor((row.priceItemCount * (100 - row.discountRate)) / 100)
}

async function load(): Promise<void> {
  loading.value = true
  try {
    const result = await listProducts({ ...query, keyword: query.keyword || undefined, status: query.status || undefined })
    rows.value = result.items
    total.value = result.total
  } catch {
    // 错误提示已由 http 层给出；保留当前列表
  } finally {
    loading.value = false
  }
}

async function loadShopIds(): Promise<void> {
  try {
    shopIds.value = await listShopIds()
  } catch {
    // 筛选项加载失败不影响列表使用
  }
}

function search(): void {
  query.page = 1
  void load()
}

function openEdit(row?: ShopProductItem): void {
  dialog.isEdit = !!row
  if (row) {
    const { updatedAt: _updatedAt, ...rest } = row
    dialog.form = { ...rest }
    dialog.period = row.startDate && row.endDate ? [new Date(row.startDate), new Date(row.endDate)] : null
  } else {
    dialog.form = emptyForm()
    if (query.shopId) dialog.form.shopId = query.shopId
    dialog.period = null
  }
  dialog.visible = true
  formRef.value?.clearValidate()
}

async function submit(): Promise<void> {
  if (!formRef.value) return
  const valid = await formRef.value.validate().catch(() => false)
  if (!valid) return

  const payload: ShopProductInput = {
    ...dialog.form,
    name: dialog.form.name.trim(),
    startDate: dialog.period ? toIso(dialog.period[0]) : null,
    endDate: dialog.period ? toIso(dialog.period[1]) : null,
    discountRate: dialog.form.isDiscount ? dialog.form.discountRate : 0,
    bonusAmount: dialog.form.isBonus ? dialog.form.bonusAmount : 0,
  }

  saving.value = true
  try {
    if (dialog.isEdit) await updateProduct(payload.productId, payload)
    else await createProduct(payload)
    ElMessage.success('商品已保存')
    dialog.visible = false
    await Promise.all([load(), loadShopIds()])
  } catch {
    // 错误提示已由 http 层给出，保留弹窗便于修改
  } finally {
    saving.value = false
  }
}

async function toggle(row: ShopProductItem, enabled: boolean): Promise<void> {
  togglingId.value = row.productId
  try {
    const updated = await setProductEnabled(row.productId, enabled)
    row.enablePurchase = updated.enablePurchase
    ElMessage.success(enabled ? '商品已上架' : '商品已下架')
  } catch {
    // 错误提示已由 http 层给出；开关保持原状态
  } finally {
    togglingId.value = null
  }
}

async function remove(row: ShopProductItem): Promise<void> {
  try {
    await ElMessageBox.confirm(`确定删除商品「${row.name}」（ID ${row.productId}）吗？此操作不可恢复。`, '删除商品', { type: 'warning' })
  } catch {
    return // 用户取消
  }
  try {
    await deleteProduct(row.productId)
    ElMessage.success('商品已删除')
    if (rows.value.length === 1 && query.page > 1) query.page--
    await Promise.all([load(), loadShopIds()])
  } catch {
    // 错误提示已由 http 层给出
  }
}

onMounted(() => {
  void load()
  void loadShopIds()
})
</script>

<style scoped>
.tag {
  margin-left: 6px;
}

.old-price {
  text-decoration: line-through;
  color: var(--el-text-color-secondary);
}

.form-tip {
  font-size: 12px;
  line-height: 1.5;
  width: 100%;
}

.inline-number {
  width: 130px;
  margin: 0 8px 0 12px;
}
</style>
