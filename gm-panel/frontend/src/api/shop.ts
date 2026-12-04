import { del, get, post, put } from './http'
import type { PageQuery, Paged, ShopProductInput, ShopProductItem } from './types'

export interface ShopQuery extends PageQuery {
  keyword?: string
  shopId?: number
  /** '' 全部 / on 上架 / off 下架 */
  status?: string
}

export function listProducts(query: ShopQuery) {
  return get<Paged<ShopProductItem>>('/shop/products', query)
}

export function listShopIds() {
  return get<number[]>('/shop/shop-ids')
}

export function createProduct(data: ShopProductInput) {
  return post<ShopProductItem>('/shop/products', data)
}

export function updateProduct(productId: number, data: ShopProductInput) {
  return put<ShopProductItem>(`/shop/products/${productId}`, data)
}

export function setProductEnabled(productId: number, enabled: boolean) {
  return post<ShopProductItem>(`/shop/products/${productId}/enable`, { enabled })
}

export function deleteProduct(productId: number) {
  return del<void>(`/shop/products/${productId}`)
}
