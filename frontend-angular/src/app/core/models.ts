export interface UserProfile
{
  id: number;
  username: string;
  email: string;
  role: 'user' | 'dev' | 'admin';
  created_at: string;
}

export interface PublicUser
{
  id: number;
  username: string;
}

export interface AdminUser extends UserProfile
{
  ticket_count: number;
}

export interface Ticket
{
  id: number;
  title: string;
  description: string;
  status: 'open' | 'progress' | 'closed';
  priority: 'low' | 'medium' | 'high';
  user_id: number | null;
  created_by: number | null;
  created_at: string;
  updated_at: string;
  assigned_username: string | null;
  creator_username: string | null;
  ai_suggested_priority: Ticket['priority'] | null;
  ai_urgency: 'normal' | 'high' | 'critical' | null;
  ai_category: string | null;
  ai_rationale: string | null;
  ai_confidence: number | null;
  triage_state: 'pending' | 'completed' | 'unavailable';
  deleted_at: string | null;
  deleted_by: number | null;
  deleted_by_username: string | null;
  has_screenshot?: boolean;
}

export interface TicketNotification
{
  id: number;
  ticket_id: number;
  title: string;
  message: string;
  created_at: string;
  read_at: string | null;
  ticket_deleted: boolean;
}

export interface TicketHistoryEntry
{
  id: number;
  occurred_at: string;
  actor_id: number | null;
  actor_username: string | null;
  action: 'created' | 'updated' | 'deleted';
  changes: Record<string, { old: unknown; new: unknown }>;
}

export interface AuthResponse
{
  token: string;
  user: UserProfile;
}

export interface TicketWrite
{
  title: string;
  description: string;
  priority: Ticket['priority'];
  user_id: number | null;
  screenshot?: string;
}

export interface TicketUpdate
{
  title?: string;
  description?: string;
  status?: Ticket['status'];
  priority?: Ticket['priority'];
  user_id?: number | null;
  screenshot?: string | null;
}