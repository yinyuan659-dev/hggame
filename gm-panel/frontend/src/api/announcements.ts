import { del, get, post, put } from './http'
import type {
  AnnouncementInput,
  AnnouncementItem,
  MaintenanceConfig,
  MaintenanceState,
  PageQuery,
  Paged,
} from './types'

export function listAnnouncements(query: PageQuery & { type?: string; published?: string }) {
  return get<Paged<AnnouncementItem>>('/announcements', query)
}

export function createAnnouncement(data: AnnouncementInput) {
  return post<AnnouncementItem>('/announcements', data)
}

export function updateAnnouncement(id: number, data: AnnouncementInput) {
  return put<AnnouncementItem>(`/announcements/${id}`, data)
}

export function setAnnouncementPublished(id: number, published: boolean) {
  return post<AnnouncementItem>(`/announcements/${id}/publish`, { published })
}

export function deleteAnnouncement(id: number) {
  return del<void>(`/announcements/${id}`)
}

export function fetchMaintenance() {
  return get<MaintenanceState>('/announcements/maintenance')
}

export function saveMaintenance(data: MaintenanceConfig) {
  return put<MaintenanceState>('/announcements/maintenance', data)
}
