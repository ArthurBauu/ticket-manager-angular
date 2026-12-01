import { HttpClient } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { API_BASE_URL } from './api.config';
import { AuthResponse, UserProfile } from './models';

@Injectable({ providedIn: 'root' })
export class AuthService
{
  private readonly http = inject(HttpClient);
  readonly currentUser = signal<UserProfile | null>(null);

  async restore(): Promise<boolean>
  {
    if (!sessionStorage.getItem('ticketManagerToken'))
    {
      return false;
    }

    try
    {
      const response = await firstValueFrom(this.http.get<{ user: UserProfile }>(`${API_BASE_URL}/api/auth/me`));
      this.currentUser.set(response.user);
      return true;
    }
    catch
    {
      this.logout();
      return false;
    }
  }

  async login(email: string, password: string): Promise<void>
  {
    const response = await firstValueFrom(this.http.post<AuthResponse>(`${API_BASE_URL}/api/auth/login`, { email, password }));
    this.setSession(response);
  }

  async register(username: string, email: string, password: string): Promise<void>
  {
    const response = await firstValueFrom(this.http.post<AuthResponse>(`${API_BASE_URL}/api/auth/register`, { username, email, password }));
    this.setSession(response);
  }

  logout(): void
  {
    sessionStorage.removeItem('ticketManagerToken');
    this.currentUser.set(null);
  }

  private setSession(response: AuthResponse): void
  {
    sessionStorage.setItem('ticketManagerToken', response.token);
    this.currentUser.set(response.user);
  }
}