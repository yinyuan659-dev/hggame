import { del, get, post, put } from './http'
import type { GmMailItem, MailTemplateInput, MailTemplateItem, PageQuery, Paged, SendMailRequest } from './types'

export function listMails(query: PageQuery & { keyword?: string; targetType?: string }) {
  return get<Paged<GmMailItem>>('/mails', query)
}

export function sendMail(data: SendMailRequest) {
  return post<GmMailItem>('/mails/send', data)
}

export function listMailTemplates() {
  return get<MailTemplateItem[]>('/mails/templates')
}

export function createMailTemplate(data: MailTemplateInput) {
  return post<MailTemplateItem>('/mails/templates', data)
}

export function updateMailTemplate(id: number, data: MailTemplateInput) {
  return put<MailTemplateItem>(`/mails/templates/${id}`, data)
}

export function deleteMailTemplate(id: number) {
  return del<void>(`/mails/templates/${id}`)
}
