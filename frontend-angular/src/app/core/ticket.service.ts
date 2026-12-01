import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_BASE_URL } from './api.config';
import { AdminUser, PublicUser, Ticket, TicketHistoryEntry, TicketNotification, TicketUpdate, TicketWrite, UserProfile } from './models';

@Injectable({ providedIn: 'root' })
export class TicketService
{
  private readonly http = inject(HttpClient);

  list(): Promise<Ticket[]>
  {
    return firstValueFrom(this.http.get<Ticket[]>(`${API_BASE_URL}/api/tickets`));
  }

  get(id: number): Promise<Ticket>
  {
    return firstValueFrom(this.http.get<Ticket>(`${API_BASE_URL}/api/tickets/${id}`));
  }

  listDeleted(): Promise<Ticket[]>
  {
    return firstValueFrom(this.http.get<Ticket[]>(`${API_BASE_URL}/api/admin/deleted-tickets`));
  }

  listHistory(id: number): Promise<TicketHistoryEntry[]>
  {
    return firstValueFrom(this.http.get<TicketHistoryEntry[]>(`${API_BASE_URL}/api/admin/tickets/${id}/history`));
  }

  listUsers(): Promise<PublicUser[]>
  {
    return firstValueFrom(this.http.get<PublicUser[]>(`${API_BASE_URL}/api/users`));
  }

  listAdminUsers(): Promise<AdminUser[]>
  {
    return firstValueFrom(this.http.get<AdminUser[]>(`${API_BASE_URL}/api/admin/users`));
  }

  async deleteUser(id: number): Promise<void>
  {
    await firstValueFrom(this.http.delete<void>(`${API_BASE_URL}/api/admin/users/${id}`));
  }

  changeRole(id: number, role: UserProfile['role']): Promise<UserProfile>
  {
    return firstValueFrom(this.http.patch<UserProfile>(`${API_BASE_URL}/api/admin/users/${id}/role`, { role }));
  }

  getScreenshot(id: number): Promise<Blob>
  {
    return firstValueFrom(this.http.get(`${API_BASE_URL}/api/tickets/${id}/screenshot`, { responseType: 'blob' }));
  }

  listNotifications(): Promise<TicketNotification[]>
  {
    return firstValueFrom(this.http.get<TicketNotification[]>(`${API_BASE_URL}/api/notifications`));
  }

  markNotificationRead(id: number): Promise<void>
  {
    return firstValueFrom(this.http.patch<void>(`${API_BASE_URL}/api/notifications/${id}/read`, {}));
  }

  create(ticket: TicketWrite): Promise<Ticket>
  {
    return firstValueFrom(this.http.post<Ticket>(`${API_BASE_URL}/api/tickets`, ticket));
  }

  update(id: number, ticket: TicketUpdate): Promise<Ticket>
  {
    return firstValueFrom(this.http.patch<Ticket>(`${API_BASE_URL}/api/tickets/${id}`, ticket));
  }

  async delete(id: number): Promise<void>
  {
    await firstValueFrom(this.http.delete<void>(`${API_BASE_URL}/api/tickets/${id}`));
  }
}

export function getErrorMessage(error: unknown): string
{
  if (typeof error === 'object' && error !== null && 'status' in error
    && error.status === 401 && sessionStorage.getItem('ticketManagerToken'))
  {
    return 'Votre session n\'est plus valide. Déconnectez-vous puis reconnectez-vous.';
  }

  if (typeof error === 'object' && error !== null && 'error' in error)
  {
    const body = (error as { error?: { message?: string; errors?: Record<string, string> } }).error;
    return body?.message ?? Object.values(body?.errors ?? {})[0] ?? 'La requête n\'a pas pu aboutir.';
  }

  return 'Impossible de joindre l\'API Ticket Manager.';
}