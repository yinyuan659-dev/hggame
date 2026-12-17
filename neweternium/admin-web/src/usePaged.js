// 服务端分页列表:page/size/q 与后端 paginate() 对应
import { reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'

export function usePaged(fetcher, extra = {}) {
  const query = reactive({ page: 1, size: 20, q: '', ...extra })
  const items = ref([])
  const total = ref(0)
  const loading = ref(false)
  async function load() {
    loading.value = true
    const r = await fetcher(query)
    loading.value = false
    if (!r.ok) { if (r.msg) ElMessage.error(r.msg); return }
    items.value = r.data.items
    total.value = r.data.total
  }
  function search() { query.page = 1; load() }
  function onSize(s) { query.size = s; query.page = 1; load() }
  function onPage(p) { query.page = p; load() }
  return { query, items, total, loading, load, search, onSize, onPage }
}

export const qs = (o) => Object.entries(o).filter(([, v]) => v !== '' && v != null)
  .map(([k, v]) => encodeURIComponent(k) + '=' + encodeURIComponent(v)).join('&')
