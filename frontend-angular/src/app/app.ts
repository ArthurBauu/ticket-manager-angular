import { CommonModule } from '@angular/common';
import { ChangeDetectorRef, Component, DestroyRef, ElementRef, ViewChild, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService } from './core/auth.service';
import { AdminUser, Ticket, TicketHistoryEntry, TicketNotification, TicketUpdate, UserProfile } from './core/models';
import { getErrorMessage, TicketService } from './core/ticket.service';

interface Confirmation
{
  title: string;
  subject: string;
  message: string;
  confirmLabel: string;
  destructive: boolean;
}

@Component({
  selector: 'app-root',
  imports: [CommonModule, FormsModule],
  templateUrl: './app.html',
})
export class App {
  private readonly auth = inject(AuthService);
  private readonly ticketService = inject(TicketService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private historyRequest = 0;
  private notificationRequest = 0;
  private notificationTimer: ReturnType<typeof setInterval> | null = null;
  private resolveConfirmation: ((confirmed: boolean) => void) | null = null;
  @ViewChild('confirmationDialog', { static: true }) private confirmationDialog!: ElementRef<HTMLDialogElement>;

  readonly currentUser = this.auth.currentUser;
  readonly view = signal<'auth' | 'tickets' | 'detail' | 'admin' | 'deleted'>('auth');
  readonly authMode = signal<'login' | 'register'>('login');
  readonly isBusy = signal(false);
  readonly isLoading = signal(false);
  readonly errorMessage = signal('');
  readonly tickets = signal<Ticket[]>([]);
  readonly deletedTickets = signal<Ticket[]>([]);
  readonly ticketHistory = signal<TicketHistoryEntry[]>([]);
  readonly historyLoading = signal(false);
  readonly historyError = signal('');
  readonly notifications = signal<TicketNotification[]>([]);
  readonly users = signal<{ id: number; username: string }[]>([]);
  readonly adminUsers = signal<AdminUser[]>([]);
  readonly selectedTicketId = signal<number | null>(null);
  readonly editingId = signal<number | null>(null);
  readonly statusFilter = signal<'all' | Ticket['status']>('all');
  readonly assignmentFilter = signal<'all' | 'mine'>('all');
  readonly priorityFilter = signal<'all' | Ticket['priority']>('all');
  readonly searchTerm = signal('');
  readonly page = signal(1);
  readonly showNotifications = signal(false);
  readonly confirmation = signal<Confirmation | null>(null);
  readonly screenshotPreview = signal<string | null>(null);
  readonly screenshotError = signal('');
  readonly detailScreenshotUrl = signal<string | null>(null);
  readonly editScreenshotPreview = signal<string | null>(null);
  readonly editScreenshotError = signal('');
  readonly editError = signal('');

  readonly visibleTicketHistory = computed(() => this.ticketHistory()
    .map((entry) => ({
      ...entry,
      visibleChanges: Object.entries(entry.changes)
        .filter(([key, change]) => key !== 'created_by' && key !== 'triage_state'
          && !(change.old === null && change.new === null)),
    }))
    .filter((entry) => entry.visibleChanges.length > 0));
  readonly isAdmin = computed(() => this.currentUser()?.role === 'admin');
  readonly canWorkflow = computed(() => this.currentUser()?.role === 'admin' || this.currentUser()?.role === 'dev');
  readonly selectedTicket = computed(() => (this.isAdmin()
    ? this.deletedTickets().find((ticket) => ticket.id === this.selectedTicketId())
    : undefined) ?? this.tickets().find((ticket) => ticket.id === this.selectedTicketId()) ?? null);
  readonly filteredTickets = computed(() => {
    const search = this.searchTerm().trim().toLowerCase();

    return this.tickets().filter((ticket) =>
      (this.statusFilter() === 'all' || ticket.status === this.statusFilter())
      && (!this.canWorkflow() || this.assignmentFilter() === 'all' || ticket.user_id === this.currentUser()?.id)
      && (this.priorityFilter() === 'all' || ticket.priority === this.priorityFilter())
      && (!search || `${ticket.title} ${ticket.description}`.toLowerCase().includes(search)),
    );
  });
  readonly pageCount = computed(() => Math.max(1, Math.ceil(this.filteredTickets().length / 5)));
  readonly pagedTickets = computed(() => this.filteredTickets().slice((this.page() - 1) * 5, this.page() * 5));
  readonly pageNumbers = computed(() => Array.from({ length: this.pageCount() }, (_, index) => index + 1));
  readonly openCount = computed(() => this.tickets().filter((ticket) => ticket.status === 'open').length);
  readonly progressCount = computed(() => this.tickets().filter((ticket) => ticket.status === 'progress').length);
  readonly closedCount = computed(() => this.tickets().filter((ticket) => ticket.status === 'closed').length);
  readonly unreadNotificationCount = computed(() => this.notifications().filter((notification) => notification.read_at === null).length);

  authUsername = '';
  authEmail = '';
  authPassword = '';
  newTitle = '';
  newDescription = '';
  newPriority: Ticket['priority'] = 'medium';
  newAssignee = '';
  newScreenshot: File | null = null;
  editScreenshot: File | null = null;
  removeEditScreenshot = false;
  private screenshotRequest = 0;
  editDraft = {
    title: '',
    description: '',
    status: 'open' as Ticket['status'],
    priority: 'medium' as Ticket['priority'],
    userId: '',
  };

  constructor()
  {
    inject(DestroyRef).onDestroy(() => this.resolveConfirmation?.(false));
    inject(DestroyRef).onDestroy(() => this.clearEditScreenshot());
    inject(DestroyRef).onDestroy(() => this.stopNotificationRefresh());
    void this.initialize();
  }

  async submitAuth(): Promise<void>
  {
    this.errorMessage.set('');
    if (this.authMode() === 'register'
      && (this.authPassword.length < 8 || !/\p{Lu}/u.test(this.authPassword) || !/\p{Nd}/u.test(this.authPassword)))
    {
      this.errorMessage.set('Le mot de passe doit contenir au moins 8 caractères, une majuscule et un chiffre');
      return;
    }

    this.isBusy.set(true);

    try
    {
      if (this.authMode() === 'register')
      {
        await this.auth.register(this.authUsername, this.authEmail, this.authPassword);
      }
      else
      {
        await this.auth.login(this.authEmail, this.authPassword);
      }

      this.view.set('tickets');
      this.startNotificationRefresh();
      await this.loadDashboard();
    }
    catch (error)
    {
      this.errorMessage.set(getErrorMessage(error));
    }
    finally
    {
      this.isBusy.set(false);
    }
  }

  async logout(): Promise<void>
  {
    this.stopNotificationRefresh();
    this.auth.logout();
    this.view.set('auth');
    this.authMode.set('login');
    this.tickets.set([]);
    this.deletedTickets.set([]);
    this.ticketHistory.set([]);
    this.historyRequest++;
    this.historyLoading.set(false);
    this.historyError.set('');
    this.notifications.set([]);
    this.users.set([]);
    this.errorMessage.set('');
    this.screenshotRequest++;
    this.clearDetailScreenshot();
    this.clearScreenshot();
    this.cancelEdit();
  }

  async createTicket(): Promise<void>
  {
    if (!this.newTitle.trim())
    {
      return;
    }

    this.errorMessage.set('');

    try
    {
      const ticket = await this.ticketService.create({
        title: this.newTitle.trim(),
        description: this.newDescription.trim(),
        priority: this.newPriority,
        user_id: this.canWorkflow() && this.newAssignee ? Number(this.newAssignee) : null,
        ...(this.newScreenshot ? { screenshot: await this.readFile(this.newScreenshot) } : {}),
      });

      this.tickets.update((tickets) => [...tickets, ticket]);
      await this.loadNotifications();
      this.newTitle = '';
      this.newDescription = '';
      this.newPriority = 'medium';
      this.newAssignee = '';
      this.clearScreenshot();
      this.page.set(1);
    }
    catch (error)
    {
      this.errorMessage.set(getErrorMessage(error));
    }
  }

  onScreenshotSelected(event: Event): void
  {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    this.clearScreenshot();

    if (!file)
    {
      return;
    }

    const error = this.validateScreenshot(file);
    if (error)
    {
      this.screenshotError.set(error);
      input.value = '';
      return;
    }

    this.newScreenshot = file;
    this.screenshotPreview.set(URL.createObjectURL(file));
  }

  private validateScreenshot(file: File): string | null
  {
    if (!['image/png', 'image/jpeg', 'image/gif', 'image/webp'].includes(file.type))
    {
      return 'La capture d\'écran doit être une image PNG, JPEG, GIF ou WebP.';
    }

    if (file.size > 2 * 1024 * 1024)
    {
      return 'La capture d\'écran ne doit pas dépasser 2 Mo.';
    }

    return null;
  }

  clearScreenshot(input?: HTMLInputElement): void
  {
    const preview = this.screenshotPreview();
    if (preview)
    {
      URL.revokeObjectURL(preview);
    }

    this.newScreenshot = null;
    this.screenshotPreview.set(null);
    this.screenshotError.set('');
    if (input)
    {
      input.value = '';
    }
  }

  private readFile(file: File): Promise<string>
  {
    return new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => resolve(String(reader.result));
      reader.onerror = () => reject(new Error('Lecture du fichier impossible'));
      reader.readAsDataURL(file);
    });
  }

  beginEdit(ticket: Ticket): void
  {
    this.clearEditScreenshot();
    this.editError.set('');
    this.removeEditScreenshot = false;
    this.editingId.set(ticket.id);
    this.editDraft = {
      title: ticket.title,
      description: ticket.description,
      status: ticket.status,
      priority: ticket.priority,
      userId: ticket.user_id === null ? '' : String(ticket.user_id),
    };
  }

  async saveEdit(ticketId: number): Promise<void>
  {
    if (this.editScreenshotError())
    {
      return;
    }

    const ticket = this.tickets().find((item) => item.id === ticketId);
    const updates: TicketUpdate = { priority: this.editDraft.priority };

    if (!ticket || this.canManage(ticket))
    {
      updates.title = this.editDraft.title.trim();
      updates.description = this.editDraft.description.trim();
    }

    if (this.canWorkflow())
    {
      updates.status = this.editDraft.status;
      updates.user_id = this.editDraft.userId ? Number(this.editDraft.userId) : null;
    }

    if (this.editScreenshot)
    {
      try
      {
        updates.screenshot = await this.readFile(this.editScreenshot);
      }
      catch
      {
        this.editScreenshotError.set('Impossible de lire la capture d\'écran.');
        return;
      }
    }
    else if (this.removeEditScreenshot)
    {
      updates.screenshot = null;
    }

    await this.updateTicket(ticketId, updates);
  }

  onEditScreenshotSelected(event: Event): void
  {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    this.clearEditScreenshot();
    if (!file)
    {
      return;
    }

    const error = this.validateScreenshot(file);
    if (error)
    {
      this.editScreenshotError.set(error);
      input.value = '';
      return;
    }

    this.removeEditScreenshot = false;
    this.editScreenshot = file;
    this.editScreenshotPreview.set(URL.createObjectURL(file));
  }

  clearEditScreenshot(input?: HTMLInputElement): void
  {
    const preview = this.editScreenshotPreview();
    if (preview)
    {
      URL.revokeObjectURL(preview);
    }
    this.editScreenshot = null;
    this.editScreenshotPreview.set(null);
    this.editScreenshotError.set('');
    if (input)
    {
      input.value = '';
    }
  }

  cancelEdit(): void
  {
    this.clearEditScreenshot();
    this.editError.set('');
    this.removeEditScreenshot = false;
    this.editingId.set(null);
  }

  async toggleStatus(ticket: Ticket): Promise<void>
  {
    const user = this.currentUser();
    const updates: TicketUpdate = { status: ticket.status === 'open' ? 'progress' : 'open' };
    if (ticket.status === 'open' && user?.role === 'dev')
    {
      updates.user_id = user.id;
    }

    await this.updateTicket(ticket.id, updates);
  }

  async updateTicket(ticketId: number, updates: TicketUpdate): Promise<void>
  {
    const ticket = this.tickets().find((item) => item.id === ticketId);
    if (ticket && ticket.status !== 'closed' && updates.status === 'closed'
      && !await this.confirm({
        title: 'Fermer ce ticket ?',
        subject: `#${ticket.id} · ${ticket.title}`,
        message: 'Une fois fermé, seul un administrateur pourra le modifier, le remettre en traitement ou le supprimer.',
        confirmLabel: 'Fermer le ticket',
        destructive: false,
      }))
    {
      return;
    }

    this.errorMessage.set('');
    if (this.editingId() === ticketId)
    {
      this.editError.set('');
    }

    try
    {
      const updated = await this.ticketService.update(ticketId, updates);
      this.tickets.update((tickets) => tickets.map((ticket) => ticket.id === ticketId ? updated : ticket));
      if (this.editingId() === ticketId)
      {
        this.cancelEdit();
      }
      if (updated.user_id !== ticket?.user_id
        && (updated.user_id === this.currentUser()?.id || ticket?.user_id === this.currentUser()?.id))
      {
        await this.loadNotifications();
      }
    }
    catch (error)
    {
      if (this.editingId() === ticketId)
      {
        const message = await this.getEditErrorMessage(ticketId, error);
        if (this.editingId() === ticketId)
        {
          this.editError.set(message);
        }
      }
      else
      {
        this.errorMessage.set(getErrorMessage(error));
      }
    }
  }

  private async getEditErrorMessage(ticketId: number, error: unknown): Promise<string>
  {
    const status = typeof error === 'object' && error !== null && 'status' in error ? error.status : null;
    if (status === 404)
    {
      return 'Ce ticket a été supprimé ou n’existe plus. Vos modifications n’ont pas été enregistrées.';
    }
    if (status !== 403 && status !== 409)
    {
      return getErrorMessage(error);
    }

    try
    {
      const current = await this.ticketService.get(ticketId);
      if (current.status === 'closed' && !this.isAdmin())
      {
        return 'Ce ticket a été fermé pendant votre modification. Vos modifications n’ont pas été enregistrées.';
      }
    }
    catch (verificationError)
    {
      if (typeof verificationError === 'object' && verificationError !== null
        && 'status' in verificationError && verificationError.status === 404)
      {
        return 'Ce ticket a été supprimé ou n’existe plus. Vos modifications n’ont pas été enregistrées.';
      }
      return `${getErrorMessage(error)} Impossible de vérifier l’état du ticket : ${getErrorMessage(verificationError)}`;
    }
    return getErrorMessage(error);
  }

  async deleteTicket(ticket: Ticket): Promise<void>
  {
    if (!await this.confirm({
      title: 'Supprimer ce ticket ?',
      subject: `#${ticket.id} · ${ticket.title}`,
      message: 'Ce ticket sera retiré de la file et restera visible pour les administrateurs.',
      confirmLabel: 'Supprimer le ticket',
      destructive: true,
    }))
    {
      return;
    }

    this.errorMessage.set('');

    try
    {
      await this.ticketService.delete(ticket.id);
      this.tickets.update((tickets) => tickets.filter((item) => item.id !== ticket.id));
      this.notifications.update((items) => items.map((item) => item.ticket_id === ticket.id
        ? { ...item, ticket_deleted: true }
        : item));
      this.page.set(Math.min(this.page(), this.pageCount()));
      if (this.selectedTicketId() === ticket.id)
      {
        this.view.set('tickets');
      }
    }
    catch (error)
    {
      this.errorMessage.set(getErrorMessage(error));
    }
  }

  setStatusFilter(status: 'all' | Ticket['status']): void
  {
    this.statusFilter.set(status);
    this.page.set(1);
  }

  setAssignmentFilter(filter: 'all' | 'mine'): void
  {
    this.assignmentFilter.set(filter);
    this.page.set(1);
  }

  setPriorityFilter(priority: 'all' | Ticket['priority']): void
  {
    this.priorityFilter.set(priority);
    this.page.set(1);
  }

  setSearch(value: string): void
  {
    this.searchTerm.set(value);
    this.page.set(1);
  }

  openDetails(ticket: Ticket): void
  {
    this.selectedTicketId.set(ticket.id);
    this.ticketHistory.set([]);
    this.historyError.set('');
    this.historyLoading.set(false);
    const request = ++this.historyRequest;
    this.view.set('detail');
    void this.loadScreenshot(ticket);
    if (this.isAdmin())
    {
      void this.loadHistory(ticket.id, request);
    }
  }

  private async loadScreenshot(ticket: Ticket): Promise<void>
  {
    const request = ++this.screenshotRequest;
    this.clearDetailScreenshot();

    if (!ticket.has_screenshot)
    {
      return;
    }

    try
    {
      const url = URL.createObjectURL(await this.ticketService.getScreenshot(ticket.id));
      if (this.screenshotRequest === request)
      {
        this.detailScreenshotUrl.set(url);
      }
      else
      {
        URL.revokeObjectURL(url);
      }
    }
    catch (error)
    {
      if (this.screenshotRequest === request)
      {
        this.errorMessage.set(getErrorMessage(error));
      }
    }
  }

  private clearDetailScreenshot(): void
  {
    const url = this.detailScreenshotUrl();
    if (url)
    {
      URL.revokeObjectURL(url);
    }

    this.detailScreenshotUrl.set(null);
  }

  private async loadHistory(ticketId: number, request: number): Promise<void>
  {
    this.historyLoading.set(true);
    try
    {
      const entries = await this.ticketService.listHistory(ticketId);
      if (this.isAdmin() && this.historyRequest === request)
      {
        this.ticketHistory.set(entries);
      }
    }
    catch (error)
    {
      if (this.isAdmin() && this.historyRequest === request)
      {
        this.historyError.set(getErrorMessage(error));
      }
    }
    finally
    {
      if (this.historyRequest === request)
      {
        this.historyLoading.set(false);
      }
    }
  }

  showTickets(): void
  {
    this.view.set('tickets');
  }

  async toggleNotifications(): Promise<void>
  {
    const shouldOpen = !this.showNotifications();
    this.showNotifications.set(shouldOpen);

    if (shouldOpen)
    {
      await this.loadNotifications();
    }
  }

  async markNotificationRead(notification: TicketNotification): Promise<boolean>
  {
    if (notification.read_at !== null)
    {
      return true;
    }

    try
    {
      await this.ticketService.markNotificationRead(notification.id);
      this.notificationRequest++;
      this.notifications.update((items) => items.map((item) => item.id === notification.id
        ? { ...item, read_at: new Date().toISOString() }
        : item));
      return true;
    }
    catch (error)
    {
      this.errorMessage.set(getErrorMessage(error));
      return false;
    }
  }

  async openNotification(notification: TicketNotification): Promise<void>
  {
    this.errorMessage.set('');
    this.showNotifications.set(false);
    if (!await this.markNotificationRead(notification))
    {
      return;
    }

    if (notification.ticket_deleted)
    {
      if (this.isAdmin())
      {
        await this.showDeletedTickets();
        const ticket = this.deletedTickets().find((item) => item.id === notification.ticket_id);
        if (ticket)
        {
          this.openDetails(ticket);
        }
      }
      else
      {
        this.errorMessage.set('Ce ticket a été supprimé. Sa notification reste disponible.');
      }
      return;
    }

    try
    {
      const ticket = await this.ticketService.get(notification.ticket_id);
      this.tickets.update((items) => [...items.filter((item) => item.id !== ticket.id), ticket].sort((a, b) => a.id - b.id));
      this.openDetails(ticket);
    }
    catch (error)
    {
      this.errorMessage.set(getErrorMessage(error));
    }
  }

  async showDeletedTickets(): Promise<void>
  {
    this.view.set('deleted');
    this.errorMessage.set('');
    this.isLoading.set(true);
    this.deletedTickets.set([]);

    try
    {
      this.deletedTickets.set(await this.ticketService.listDeleted());
    }
    catch (error)
    {
      this.errorMessage.set(getErrorMessage(error));
    }
    finally
    {
      this.isLoading.set(false);
    }
  }

  async showAdmin(): Promise<void>
  {
    this.view.set('admin');
    this.errorMessage.set('');

    try
    {
      this.adminUsers.set(await this.ticketService.listAdminUsers());
    }
    catch (error)
    {
      this.errorMessage.set(getErrorMessage(error));
    }
  }

  async deleteUser(user: AdminUser): Promise<void>
  {
    if (!await this.confirm({
      title: 'Supprimer cet utilisateur ?',
      subject: user.username,
      message: 'Cette action est irréversible. Ses tickets à traiter ou en cours seront désassignés et son nom sera remplacé par un identifiant sur ses tickets et son historique.',
      confirmLabel: 'Supprimer l\'utilisateur',
      destructive: true,
    }))
    {
      return;
    }

    this.errorMessage.set('');
    this.isBusy.set(true);

    try
    {
      await this.ticketService.deleteUser(user.id);
      this.adminUsers.update((items) => items.filter((item) => item.id !== user.id));
      this.users.update((items) => items.filter((item) => item.id !== user.id));
      const [tickets, users, adminUsers] = await Promise.all([
        this.ticketService.list(),
        this.ticketService.listUsers(),
        this.ticketService.listAdminUsers(),
      ]);
      this.tickets.set(tickets);
      this.users.set(users);
      this.adminUsers.set(adminUsers);
    }
    catch (error)
    {
      this.errorMessage.set(getErrorMessage(error));
    }
    finally
    {
      this.isBusy.set(false);
    }
  }

  isListedUser(userId: number): boolean
  {
    return this.users().some((user) => user.id === userId);
  }

  canManage(ticket: Ticket): boolean
  {
    const user = this.currentUser();
    return Boolean(user && ticket.deleted_at === null && (user.role === 'admin' || ticket.created_by === user.id));
  }

  canEdit(ticket: Ticket): boolean
  {
    const user = this.currentUser();
    return Boolean(user && ticket.deleted_at === null
      && (user.role === 'admin' || (ticket.status !== 'closed' && (ticket.created_by === user.id || user.role === 'dev'))));
  }

  canDelete(ticket: Ticket): boolean
  {
    return this.canManage(ticket) && (ticket.status !== 'closed' || this.isAdmin());
  }

  canChangeStatus(ticket: Ticket): boolean
  {
    return ticket.deleted_at === null && this.canWorkflow() && (ticket.status !== 'closed' || this.isAdmin());
  }

  statusLabel(status: Ticket['status']): string
  {
    return { open: 'À traiter', progress: 'En cours', closed: 'Fermé' }[status];
  }

  priorityLabel(priority: Ticket['priority'] | null): string
  {
    return priority === null ? '' : { low: 'Basse', medium: 'Moyenne', high: 'Haute' }[priority];
  }

  urgencyLabel(urgency: Ticket['ai_urgency']): string
  {
    return urgency === null ? '' : { normal: 'normale', high: 'élevée', critical: 'critique' }[urgency];
  }

  triageStateLabel(state: Ticket['triage_state']): string
  {
    return { pending: 'en attente', completed: 'terminé', unavailable: 'indisponible' }[state];
  }

  roleLabel(role: UserProfile['role']): string
  {
    return { user: 'Utilisateur', dev: 'Développeur', admin: 'Administrateur' }[role];
  }

  actionLabel(action: TicketHistoryEntry['action']): string
  {
    return { created: 'création', updated: 'modification', deleted: 'suppression' }[action];
  }

  async changeRole(user: AdminUser, role: UserProfile['role']): Promise<void>
  {
    if (role === user.role)
    {
      return;
    }

    this.errorMessage.set('');
    this.isBusy.set(true);

    try
    {
      const updated = await this.ticketService.changeRole(user.id, role);
      this.adminUsers.update((items) => items.map((item) => item.id === user.id ? { ...item, role: updated.role } : item));
      this.users.set(await this.ticketService.listUsers());
    }
    catch (error)
    {
      this.errorMessage.set(getErrorMessage(error));
      this.adminUsers.update((items) => [...items]);
    }
    finally
    {
      this.isBusy.set(false);
    }
  }

  private confirm(confirmation: Confirmation): Promise<boolean>
  {
    if (this.resolveConfirmation)
    {
      return Promise.resolve(false);
    }

    this.confirmation.set(confirmation);
    this.changeDetector.detectChanges();
    const dialog = this.confirmationDialog.nativeElement;
    dialog.returnValue = '';

    return new Promise<boolean>((resolve) => {
      this.resolveConfirmation = resolve;
      dialog.showModal();
    });
  }

  onConfirmationClosed(): void
  {
    const resolve = this.resolveConfirmation;
    this.resolveConfirmation = null;
    this.confirmation.set(null);
    resolve?.(this.confirmationDialog.nativeElement.returnValue === 'confirm');
  }

  cancelConfirmation(event: Event): void
  {
    event.preventDefault();
    this.confirmationDialog.nativeElement.close('cancel');
  }

  private async initialize(): Promise<void>
  {
    if (await this.auth.restore())
    {
      this.view.set('tickets');
      this.startNotificationRefresh();
      await this.loadDashboard();
    }
  }

  private async loadDashboard(): Promise<void>
  {
    this.isLoading.set(true);
    this.errorMessage.set('');

    try
    {
      const [tickets, users] = await Promise.all([
        this.ticketService.list(),
        this.ticketService.listUsers(),
      ]);
      this.tickets.set(tickets);
      this.users.set(users);
      await this.loadNotifications();
    }
    catch (error)
    {
      this.errorMessage.set(getErrorMessage(error));
    }
    finally
    {
      this.isLoading.set(false);
    }
  }

  private startNotificationRefresh(): void
  {
    this.stopNotificationRefresh();
    this.notificationTimer = setInterval(() => {
      if (this.currentUser())
      {
        void this.loadNotifications();
      }
    }, 10_000);
  }

  private stopNotificationRefresh(): void
  {
    if (this.notificationTimer !== null)
    {
      clearInterval(this.notificationTimer);
      this.notificationTimer = null;
    }
    this.notificationRequest++;
  }

  private async loadNotifications(): Promise<void>
  {
    const request = ++this.notificationRequest;
    const userId = this.currentUser()?.id;
    try
    {
      const notifications = await this.ticketService.listNotifications();
      if (request === this.notificationRequest && userId === this.currentUser()?.id)
      {
        this.notifications.set(notifications);
      }
    }
    catch (error)
    {
      if (request === this.notificationRequest && userId === this.currentUser()?.id)
      {
        this.errorMessage.set(getErrorMessage(error));
      }
    }
  }
}
