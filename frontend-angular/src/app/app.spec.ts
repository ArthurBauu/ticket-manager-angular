import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { vi } from 'vitest';
import { App } from './app';
import { AuthService } from './core/auth.service';
import { AdminUser, Ticket, TicketHistoryEntry, TicketNotification } from './core/models';
import { getErrorMessage, TicketService } from './core/ticket.service';

describe('App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
    }).compileComponents();
  });

  // Vérifie que le composant principal peut être instancié dans l'environnement de test Angular.
  it('should create the app', () => {
    const fixture = TestBed.createComponent(App);
    const app = fixture.componentInstance;
    expect(app).toBeTruthy();
  });

  it.each([
    { role: 'dev' as const, id: 3, filterVisible: true },
    { role: 'admin' as const, id: 1, filterVisible: true },
    { role: 'user' as const, id: 2, filterVisible: false },
  ])('filters assigned tickets for $role only', async ({ role, id, filterVisible }) => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const app = fixture.componentInstance;
    TestBed.inject(AuthService).currentUser.set({
      id, username: role, email: 'test@example.test', role, created_at: '',
    });
    const makeTicket = (ticketId: number, userId: number | null, status: Ticket['status']): Ticket => ({
      id: ticketId, title: `Issue ${ticketId}`, description: '', status, priority: 'medium',
      user_id: userId, created_by: 2, created_at: '', updated_at: '', assigned_username: null,
      creator_username: 'owner', ai_suggested_priority: null, ai_urgency: null, ai_category: null,
      ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    });
    app.tickets.set([
      makeTicket(1, id, 'open'),
      makeTicket(2, id, 'closed'),
      makeTicket(3, 4, 'open'),
      makeTicket(4, null, 'open'),
    ]);
    app.view.set('tickets');
    app.setAssignmentFilter('mine');
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[aria-label="Filtrer par assignation"]') !== null).toBe(filterVisible);
    expect(app.filteredTickets().map((ticket) => ticket.id)).toEqual(filterVisible ? [1, 2] : [1, 2, 3, 4]);
  });

  // Affiche la connexion, clique sur l'inscription et vérifie que le formulaire change.
  it('shows the sign-in form and switches to registration', async () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    await fixture.whenStable();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('h2')?.textContent).toContain('Connexion');

    const createAccountButton = Array.from(compiled.querySelectorAll('button'))
      .find((button) => button.textContent?.includes('Créer un compte'));
    createAccountButton?.click();
    fixture.detectChanges();

    expect(compiled.querySelector('input[name="username"]')).toBeTruthy();
    expect(compiled.querySelector('h2')?.textContent).toContain('Créer un compte');
  });

  it('validates password strength only when registering', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const app = fixture.componentInstance;
    const auth = TestBed.inject(AuthService);
    const register = vi.spyOn(auth, 'register').mockRejectedValue(new Error('test'));
    const login = vi.spyOn(auth, 'login').mockRejectedValue(new Error('test'));

    app.authMode.set('register');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Au moins 8 caractères, une majuscule et un chiffre');
    for (const password of ['Court1', 'sansmajuscule1', 'SansChiffre']) {
      app.authPassword = password;
      await app.submitAuth();
      expect(app.errorMessage()).toContain('une majuscule et un chiffre');
      expect(register).not.toHaveBeenCalled();
    }

    app.authPassword = 'élèveÉ١xx';
    await app.submitAuth();
    expect(register).toHaveBeenCalledOnce();

    app.authMode.set('login');
    app.authPassword = 'ancienmdp';
    await app.submitAuth();
    expect(login).toHaveBeenCalledOnce();
  });

  it.each([
    { role: 'user' as const, id: 2 },
    { role: 'dev' as const, id: 3 },
    { role: 'admin' as const, id: 1 },
  ])('allows $role to replace or remove a screenshot while editing', async ({ role, id }) => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    TestBed.inject(AuthService).currentUser.set({ id, username: role, email: 'test@example.test', role, created_at: '' });
    const ticket: Ticket = {
      id: 12, title: 'Issue', description: '', status: 'open', priority: 'medium',
      user_id: null, created_by: 2, created_at: '', updated_at: '', assigned_username: null,
      creator_username: 'owner', ai_suggested_priority: null, ai_urgency: null, ai_category: null,
      ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: null, deleted_by: null, deleted_by_username: null, has_screenshot: true,
    };
    const app = fixture.componentInstance;
    const update = vi.spyOn(TestBed.inject(TicketService), 'update').mockResolvedValue(ticket);
    app.tickets.set([ticket]);
    app.showTickets();
    app.beginEdit(ticket);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('input[id="editScreenshot-12"]')).toBeTruthy();

    await app.saveEdit(ticket.id);
    expect(update.mock.calls[0][1].screenshot).toBeUndefined();

    app.beginEdit(ticket);
    app.editScreenshot = new File(['image'], 'capture.png', { type: 'image/png' });
    await app.saveEdit(ticket.id);
    expect(update.mock.calls[1][1].screenshot).toMatch(/^data:image\/png;base64,/);

    app.beginEdit(ticket);
    app.removeEditScreenshot = true;
    await app.saveEdit(ticket.id);
    expect(update.mock.calls[2][1].screenshot).toBeNull();
  });

  it('rejects invalid screenshot selections without saving other edits', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const app = fixture.componentInstance;
    const update = vi.spyOn(TestBed.inject(TicketService), 'update');
    const input = document.createElement('input');
    input.type = 'file';
    Object.defineProperty(input, 'files', { value: [new File(['bad'], 'bad.txt', { type: 'text/plain' })] });
    input.addEventListener('change', (event) => app.onEditScreenshotSelected(event));
    input.dispatchEvent(new Event('change'));

    await app.saveEdit(12);
    expect(app.editScreenshotError()).toContain('PNG');
    expect(update).not.toHaveBeenCalled();
  });

  it.each([
    { role: 'user' as const, status: 404, current: 'missing', message: 'supprimé' },
    { role: 'user' as const, status: 403, current: 'closed', message: 'fermé' },
    { role: 'dev' as const, status: 409, current: 'closed', message: 'fermé' },
    { role: 'user' as const, status: 409, current: 'missing', message: 'supprimé' },
    { role: 'user' as const, status: 409, current: 'open', message: 'Conflit' },
    { role: 'admin' as const, status: 409, current: 'closed', message: 'Conflit' },
    { role: 'user' as const, status: 403, current: 'unavailable', message: 'Impossible de vérifier' },
  ])('reports a $current ticket after a $role edit fails with $status', async ({ role, status, current, message }) => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    TestBed.inject(AuthService).currentUser.set({
      id: 2, username: 'owner', email: 'owner@example.test', role, created_at: '',
    });
    const ticket: Ticket = {
      id: 12, title: 'Issue', description: '', status: 'open', priority: 'medium',
      user_id: null, created_by: 2, created_at: '', updated_at: '', assigned_username: null,
      creator_username: 'owner', ai_suggested_priority: null, ai_urgency: null, ai_category: null,
      ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const app = fixture.componentInstance;
    const service = TestBed.inject(TicketService);
    vi.spyOn(service, 'update').mockRejectedValue(new HttpErrorResponse({ status, error: { message: 'Conflit' } }));
    const get = vi.spyOn(service, 'get');
    if (current === 'missing' || current === 'unavailable') {
      get.mockRejectedValue(new HttpErrorResponse({ status: current === 'missing' ? 404 : 500 }));
    } else {
      get.mockResolvedValue({ ...ticket, status: current === 'closed' ? 'closed' : 'open' });
    }
    app.tickets.set([ticket]);
    app.showTickets();
    app.beginEdit(ticket);
    app.editDraft.title = 'Brouillon';
    await app.saveEdit(ticket.id);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.edit-form [role="alert"]')?.textContent).toContain(message);
    expect(app.editingId()).toBe(ticket.id);
    expect(app.editDraft.title).toBe('Brouillon');
    expect(get).toHaveBeenCalledTimes(status === 404 ? 0 : 1);
    app.cancelEdit();
    expect(app.editError()).toBe('');
  });

  it('refreshes notifications during a session and stops after logout', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const app = fixture.componentInstance;
    const auth = TestBed.inject(AuthService);
    const service = TestBed.inject(TicketService);
    vi.spyOn(auth, 'login').mockImplementation(async () => {
      auth.currentUser.set({ id: 2, username: 'dev', email: 'dev@example.test', role: 'dev', created_at: '' });
    });
    vi.spyOn(service, 'list').mockResolvedValue([]);
    vi.spyOn(service, 'listUsers').mockResolvedValue([]);
    const listNotifications = vi.spyOn(service, 'listNotifications').mockResolvedValue([]);
    vi.useFakeTimers();
    try {
      await app.submitAuth();
      expect(listNotifications).toHaveBeenCalledTimes(1);
      await vi.advanceTimersByTimeAsync(10_000);
      expect(listNotifications).toHaveBeenCalledTimes(2);
      await app.logout();
      await vi.advanceTimersByTimeAsync(10_000);
      expect(listNotifications).toHaveBeenCalledTimes(2);
    } finally {
      fixture.destroy();
      vi.useRealTimers();
    }
  });

  it('refreshes notifications immediately after assigning a ticket to oneself', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const app = fixture.componentInstance;
    TestBed.inject(AuthService).currentUser.set({
      id: 2, username: 'dev', email: 'dev@example.test', role: 'dev', created_at: '',
    });
    const ticket: Ticket = {
      id: 12, title: 'Panne', description: '', status: 'open', priority: 'medium',
      user_id: null, created_by: 3, created_at: '', updated_at: '', assigned_username: null,
      creator_username: 'owner', ai_suggested_priority: 'high', ai_urgency: 'critical', ai_category: 'Panne',
      ai_rationale: 'Service indisponible.', ai_confidence: 0.9, triage_state: 'completed',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const service = TestBed.inject(TicketService);
    vi.spyOn(service, 'update').mockResolvedValue({ ...ticket, user_id: 2 });
    const listNotifications = vi.spyOn(service, 'listNotifications').mockResolvedValue([]);
    app.tickets.set([ticket]);

    await app.updateTicket(ticket.id, { user_id: 2 });

    expect(listNotifications).toHaveBeenCalledOnce();
  });

  it('refreshes notifications immediately after removing one’s own assignment', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const app = fixture.componentInstance;
    TestBed.inject(AuthService).currentUser.set({
      id: 2, username: 'dev', email: 'dev@example.test', role: 'dev', created_at: '',
    });
    const ticket: Ticket = {
      id: 12, title: 'Panne', description: '', status: 'open', priority: 'medium',
      user_id: 2, created_by: 3, created_at: '', updated_at: '', assigned_username: 'dev',
      creator_username: 'owner', ai_suggested_priority: 'high', ai_urgency: 'critical', ai_category: 'Panne',
      ai_rationale: 'Service indisponible.', ai_confidence: 0.9, triage_state: 'completed',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const service = TestBed.inject(TicketService);
    vi.spyOn(service, 'update').mockResolvedValue({ ...ticket, user_id: null });
    const listNotifications = vi.spyOn(service, 'listNotifications').mockResolvedValue([]);
    app.tickets.set([ticket]);

    await app.updateTicket(ticket.id, { user_id: null });

    expect(listNotifications).toHaveBeenCalledOnce();
  });

  it.each([null, 4, 2])('assigns the starting developer when the previous assignee is %s', async (previousAssignee) => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const app = fixture.componentInstance;
    TestBed.inject(AuthService).currentUser.set({
      id: 2, username: 'dev', email: 'dev@example.test', role: 'dev', created_at: '',
    });
    const ticket: Ticket = {
      id: 12, title: 'Panne', description: '', status: 'open', priority: 'medium',
      user_id: previousAssignee, created_by: 3, created_at: '', updated_at: '', assigned_username: null,
      creator_username: 'owner', ai_suggested_priority: 'high', ai_urgency: 'critical', ai_category: 'Panne',
      ai_rationale: 'Service indisponible.', ai_confidence: 0.9, triage_state: 'completed',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const service = TestBed.inject(TicketService);
    const update = vi.spyOn(service, 'update').mockResolvedValue({ ...ticket, status: 'progress', user_id: 2 });
    const notifications = vi.spyOn(service, 'listNotifications').mockResolvedValue([]);
    app.tickets.set([ticket]);
    app.showTickets();
    fixture.detectChanges();

    const start = Array.from(fixture.nativeElement.querySelectorAll('.ticket-actions button') as NodeListOf<HTMLButtonElement>)
      .find((button) => button.textContent?.trim() === 'Démarrer');
    expect(start).toBeDefined();
    start!.click();
    await fixture.whenStable();

    expect(update).toHaveBeenCalledWith(12, { status: 'progress', user_id: 2 });
    expect(notifications).toHaveBeenCalledTimes(previousAssignee === 2 ? 0 : 1);
    expect(app.tickets()[0].user_id).toBe(2);
  });

  it('does not reassign when reopening or when an admin starts a ticket', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const app = fixture.componentInstance;
    const auth = TestBed.inject(AuthService);
    const ticket: Ticket = {
      id: 12, title: 'Panne', description: '', status: 'open', priority: 'medium',
      user_id: 4, created_by: 3, created_at: '', updated_at: '', assigned_username: 'autre',
      creator_username: 'owner', ai_suggested_priority: null, ai_urgency: null, ai_category: null,
      ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const update = vi.spyOn(TestBed.inject(TicketService), 'update').mockResolvedValue(ticket);
    app.tickets.set([ticket]);
    auth.currentUser.set({ id: 1, username: 'admin', email: 'admin@example.test', role: 'admin', created_at: '' });
    await app.toggleStatus(ticket);
    expect(update).toHaveBeenLastCalledWith(12, { status: 'progress' });

    auth.currentUser.set({ id: 2, username: 'dev', email: 'dev@example.test', role: 'dev', created_at: '' });
    await app.toggleStatus({ ...ticket, status: 'progress' });
    expect(update).toHaveBeenLastCalledWith(12, { status: 'open' });
  });

  // Vérifie qu'une session refusée invite l'utilisateur connecté à se reconnecter.
  it('explains how to recover from an invalid session', () => {
    sessionStorage.setItem('ticketManagerToken', 'test-token');
    try {
      expect(getErrorMessage({ status: 401 })).toContain('reconnectez-vous');
    } finally {
      sessionStorage.removeItem('ticketManagerToken');
    }
  });

  // Vérifie que l'administrateur peut consulter l'archive et le détail sans modifier le ticket supprimé.
  it('shows deleted tickets and their details only to an admin', async () => {
    const ticket: Ticket = {
      id: 12, title: 'Archived issue', description: 'Details', status: 'open', priority: 'medium',
      user_id: null, created_by: 2, created_at: '2026-01-01T00:00:00Z', updated_at: '2026-01-01T00:00:00Z',
      assigned_username: null, creator_username: 'creator', ai_suggested_priority: null, ai_urgency: null,
      ai_category: null, ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: '2026-01-02T00:00:00Z', deleted_by: 1, deleted_by_username: 'admin',
    };
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const auth = TestBed.inject(AuthService);
    auth.currentUser.set({ id: 1, username: 'admin', email: 'admin@example.test', role: 'admin', created_at: '' });
    vi.spyOn(TestBed.inject(TicketService), 'listDeleted').mockResolvedValue([ticket]);
    vi.spyOn(TestBed.inject(TicketService), 'listHistory').mockResolvedValue([]);

    await fixture.componentInstance.showDeletedTickets();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Archived issue');
    expect(fixture.nativeElement.textContent).toContain('admin');

    fixture.componentInstance.tickets.set([{
      ...ticket, title: 'Stale active copy', deleted_at: null, deleted_by: null, deleted_by_username: null,
    }]);
    await fixture.componentInstance.openNotification({
      id: 3, ticket_id: 12, title: 'Critical ticket #12', message: 'Issue',
      created_at: '2026-01-01T00:00:00Z', read_at: '2026-01-01T00:01:00Z', ticket_deleted: true,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Supprimé par');
    expect(fixture.nativeElement.textContent).toContain('Archived issue');
    expect(fixture.nativeElement.textContent).not.toContain('Stale active copy');
    expect(fixture.nativeElement.textContent).not.toContain('Modifier le ticket');
    expect(fixture.nativeElement.textContent).not.toContain('Supprimer le ticket');

    auth.currentUser.set({ id: 2, username: 'user', email: 'user@example.test', role: 'user', created_at: '' });
    fixture.componentInstance.tickets.set([{
      ...ticket, title: 'Active issue', deleted_at: null, deleted_by: null, deleted_by_username: null,
    }]);
    fixture.componentInstance.showTickets();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Tickets supprimés');
    expect(fixture.nativeElement.textContent).toContain('Active issue');
    const active = fixture.componentInstance.tickets()[0];
    expect(fixture.nativeElement.querySelector('.ticket-actions').textContent).toContain('Supprimer');
    fixture.componentInstance.beginEdit(active);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('.edit-fields select').length).toBe(1);

    const closed: Ticket = { ...active, status: 'closed', assigned_username: 'former-user' };
    fixture.componentInstance.tickets.set([closed]);
    fixture.componentInstance.beginEdit(closed);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.edit-form')).toBeNull();
  });

  it('only offers editing, reopening or deleting a closed ticket to an admin', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const auth = TestBed.inject(AuthService);
    const ticket: Ticket = {
      id: 12, title: 'Closed issue', description: '', status: 'closed', priority: 'medium',
      user_id: null, created_by: 2, created_at: '', updated_at: '', assigned_username: null,
      creator_username: 'owner', ai_suggested_priority: null, ai_urgency: null, ai_category: null,
      ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const app = fixture.componentInstance;
    auth.currentUser.set({ id: 2, username: 'owner', email: 'owner@example.test', role: 'user', created_at: '' });
    app.tickets.set([ticket]);
    app.showTickets();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Remettre en traitement');
    expect(fixture.nativeElement.querySelector('.ticket-actions').textContent).not.toContain('Modifier');
    expect(fixture.nativeElement.querySelector('.ticket-actions').textContent).not.toContain('Supprimer');

    app.openDetails(ticket);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Modifier le ticket');
    expect(fixture.nativeElement.textContent).not.toContain('Supprimer le ticket');

    auth.currentUser.set({ id: 1, username: 'admin', email: 'admin@example.test', role: 'admin', created_at: '' });
    app.showTickets();
    app.beginEdit(ticket);
    fixture.detectChanges();
    const options = fixture.nativeElement.querySelector('.edit-fields select').querySelectorAll('option') as NodeListOf<HTMLOptionElement>;
    expect(Array.from(options).map((option) => option.value)).toEqual(['open', 'progress', 'closed']);
    expect(fixture.nativeElement.querySelectorAll('.edit-fields select').length).toBe(3);
    app.editingId.set(null);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Remettre en traitement');
    expect(fixture.nativeElement.querySelector('.ticket-actions').textContent).toContain('Modifier');
    expect(fixture.nativeElement.querySelector('.ticket-actions').textContent).toContain('Supprimer');
    vi.spyOn(TestBed.inject(TicketService), 'listHistory').mockResolvedValue([]);
    app.openDetails(ticket);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Supprimer le ticket');
  });

  it('warns before closing and keeps edits when closure is cancelled', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    TestBed.inject(AuthService).currentUser.set({
      id: 2, username: 'owner', email: 'owner@example.test', role: 'dev', created_at: '',
    });
    const ticket: Ticket = {
      id: 12, title: 'Issue', description: '', status: 'open', priority: 'medium',
      user_id: null, created_by: 2, created_at: '', updated_at: '', assigned_username: null,
      creator_username: 'owner', ai_suggested_priority: null, ai_urgency: null, ai_category: null,
      ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const app = fixture.componentInstance;
    app.tickets.set([ticket]);
    app.showTickets();
    app.beginEdit(ticket);
    app.editDraft.status = 'closed';
    const update = vi.spyOn(TestBed.inject(TicketService), 'update').mockResolvedValue({ ...ticket, status: 'closed' });
    fixture.detectChanges();
    const dialog = fixture.nativeElement.querySelector('dialog') as HTMLDialogElement;
    dialog.showModal = vi.fn(() => {
      expect(dialog.querySelector('#confirm-title')?.textContent).toContain('Fermer ce ticket ?');
    });
    dialog.close = vi.fn((value?: string) => {
      dialog.returnValue = value ?? '';
      dialog.dispatchEvent(new Event('close'));
    });

    const cancelled = app.saveEdit(ticket.id);
    fixture.detectChanges();
    expect(dialog.textContent).toContain('seul un administrateur pourra le modifier, le remettre en traitement ou le supprimer');
    expect(dialog.textContent).toContain('#12 · Issue');
    expect(update).not.toHaveBeenCalled();
    dialog.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    await cancelled;
    expect(app.editingId()).toBe(ticket.id);

    const confirmed = app.saveEdit(ticket.id);
    fixture.detectChanges();
    dialog.returnValue = 'confirm';
    dialog.dispatchEvent(new Event('close'));
    await confirmed;
    expect(update).toHaveBeenCalledWith(ticket.id, expect.objectContaining({ status: 'closed' }));
    expect(app.tickets()[0].status).toBe('closed');
  });

  it('lets a dev change status without offering delete', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    TestBed.inject(AuthService).currentUser.set({
      id: 2, username: 'assignee', email: 'assignee@example.test', role: 'dev', created_at: '',
    });
    const ticket: Ticket = {
      id: 12, title: 'Assigned issue', description: '', status: 'open', priority: 'medium',
      user_id: 2, created_by: 3, created_at: '', updated_at: '', assigned_username: 'assignee',
      creator_username: 'owner', ai_suggested_priority: null, ai_urgency: null, ai_category: null,
      ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const app = fixture.componentInstance;
    app.tickets.set([ticket]);
    app.showTickets();
    fixture.detectChanges();
    const row = fixture.nativeElement.querySelector('.ticket-row') as HTMLElement;
    expect(row.textContent).toContain('À traiter');
    expect(row.textContent).toContain('Démarrer');
    expect(row.textContent).toContain('Fermer');
    expect(row.textContent).not.toContain('Supprimer');

    app.tickets.set([{ ...ticket, status: 'closed' }]);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.ticket-row').textContent).not.toContain('Remettre en traitement');
    expect(fixture.nativeElement.querySelector('.ticket-row').textContent).not.toContain('Fermer');
  });

  it('requires confirmation before deleting a ticket', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    TestBed.inject(AuthService).currentUser.set({
      id: 2, username: 'owner', email: 'owner@example.test', role: 'user', created_at: '',
    });
    const ticket: Ticket = {
      id: 12, title: 'Issue', description: '', status: 'open', priority: 'medium',
      user_id: null, created_by: 2, created_at: '', updated_at: '', assigned_username: null,
      creator_username: 'owner', ai_suggested_priority: null, ai_urgency: null, ai_category: null,
      ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const app = fixture.componentInstance;
    app.tickets.set([ticket]);
    app.showTickets();
    const remove = vi.spyOn(TestBed.inject(TicketService), 'delete').mockResolvedValue();
    fixture.detectChanges();
    const dialog = fixture.nativeElement.querySelector('dialog') as HTMLDialogElement;
    dialog.showModal = vi.fn();

    const cancelled = app.deleteTicket(ticket);
    expect(dialog.textContent).toContain('restera visible pour les administrateurs');
    expect(remove).not.toHaveBeenCalled();
    dialog.returnValue = 'cancel';
    dialog.dispatchEvent(new Event('close'));
    await cancelled;
    expect(app.tickets()).toHaveLength(1);

    const confirmed = app.deleteTicket(ticket);
    dialog.returnValue = 'confirm';
    dialog.dispatchEvent(new Event('close'));
    await confirmed;
    expect(remove).toHaveBeenCalledWith(ticket.id);
    expect(app.tickets()).toHaveLength(0);
  });

  it('loads history only for an admin, including for a deleted ticket', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const auth = TestBed.inject(AuthService);
    const ticket: Ticket = {
      id: 12, title: 'Archived issue', description: '', status: 'closed', priority: 'medium',
      user_id: null, created_by: 2, created_at: '', updated_at: '', assigned_username: null,
      creator_username: 'owner', ai_suggested_priority: null, ai_urgency: null, ai_category: null,
      ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: '2026-01-02T00:00:00Z', deleted_by: 1, deleted_by_username: 'admin',
    };
    const listHistory = vi.spyOn(TestBed.inject(TicketService), 'listHistory').mockResolvedValue([{
      id: 1, occurred_at: '2026-01-01T00:00:00Z', actor_id: 2, actor_username: 'owner',
      action: 'updated', changes: { status: { old: 'open', new: 'closed' } },
    }]);
    const app = fixture.componentInstance;
    auth.currentUser.set({ id: 1, username: 'admin', email: 'admin@example.test', role: 'admin', created_at: '' });
    app.deletedTickets.set([ticket]);
    app.openDetails(ticket);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(listHistory).toHaveBeenCalledWith(12);
    expect(fixture.nativeElement.textContent).toContain('Historique du ticket');
    expect(fixture.nativeElement.textContent).toContain('modification · owner');
    expect(fixture.nativeElement.textContent).toContain('"open"');
    expect(fixture.nativeElement.textContent).toContain('"closed"');

    auth.currentUser.set({ id: 2, username: 'owner', email: 'owner@example.test', role: 'user', created_at: '' });
    app.tickets.set([{ ...ticket, deleted_at: null, deleted_by: null, deleted_by_username: null }]);
    app.openDetails(app.tickets()[0]);
    fixture.detectChanges();
    expect(listHistory).toHaveBeenCalledTimes(1);
    expect(fixture.nativeElement.textContent).not.toContain('Historique du ticket');
  });

  it('hides irrelevant history changes without removing meaningful values', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    TestBed.inject(AuthService).currentUser.set({
      id: 1, username: 'admin', email: 'admin@example.test', role: 'admin', created_at: '',
    });
    const ticket: Ticket = {
      id: 12, title: 'Panne', description: '', status: 'open', priority: 'medium',
      user_id: null, created_by: 11, created_at: '', updated_at: '', assigned_username: null,
      creator_username: 'owner', ai_suggested_priority: 'high', ai_urgency: 'critical', ai_category: 'Panne',
      ai_rationale: 'Service indisponible.', ai_confidence: 0.95, triage_state: 'completed',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const history: TicketHistoryEntry[] = [
      {
        id: 2, occurred_at: '', actor_id: null, actor_username: null, action: 'updated',
        changes: {
          ai_category: { old: null, new: 'Panne' },
          triage_state: { old: 'pending', new: 'completed' },
        },
      },
      {
        id: 1, occurred_at: '', actor_id: 11, actor_username: 'owner', action: 'created',
        changes: {
          created_by: { old: null, new: 11 },
          ai_urgency: { old: null, new: null },
          title: { old: null, new: 'Panne' },
          user_id: { old: 4, new: null },
          screenshot_revision: { old: null, new: 0 },
        },
      },
      {
        id: 3, occurred_at: '', actor_id: null, actor_username: null, action: 'updated',
        changes: { triage_state: { old: 'pending', new: 'unavailable' } },
      },
    ];
    vi.spyOn(TestBed.inject(TicketService), 'listHistory').mockResolvedValue(history);
    const app = fixture.componentInstance;
    app.tickets.set([ticket]);
    app.openDetails(ticket);
    await fixture.whenStable();
    fixture.detectChanges();

    const displayed = fixture.nativeElement.querySelector('.history-list') as HTMLElement;
    expect(displayed.children.length).toBe(2);
    expect(displayed.textContent).toContain('ai_category');
    expect(displayed.textContent).toContain('title');
    expect(displayed.textContent).toContain('user_id');
    expect(displayed.textContent).toContain('screenshot_revision');
    expect(displayed.textContent).not.toContain('created_by');
    expect(displayed.textContent).not.toContain('triage_state');
    expect(displayed.textContent).not.toContain('ai_urgency');
    expect(app.ticketHistory()).toEqual(history);

    app.ticketHistory.set([history[2]]);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.history-list')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Aucune modification à afficher.');
  });

  // Vérifie qu'une notification conservée informe un utilisateur non admin sans lui montrer l'archive.
  it('keeps deleted ticket notifications available to non-admin recipients', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    TestBed.inject(AuthService).currentUser.set({
      id: 2, username: 'user', email: 'user@example.test', role: 'user', created_at: '',
    });
    const service = TestBed.inject(TicketService);
    const markRead = vi.spyOn(service, 'markNotificationRead').mockResolvedValue();
    const listDeleted = vi.spyOn(service, 'listDeleted');
    const notification: TicketNotification = {
      id: 3, ticket_id: 12, title: 'Critical ticket #12', message: 'Issue',
      created_at: '2026-01-01T00:00:00Z', read_at: null, ticket_deleted: true,
    };
    fixture.componentInstance.notifications.set([notification]);

    await fixture.componentInstance.openNotification(notification);
    fixture.detectChanges();
    expect(markRead).toHaveBeenCalledWith(3);
    expect(listDeleted).not.toHaveBeenCalled();
    expect(fixture.nativeElement.textContent).toContain('Ce ticket a été supprimé');
    expect(fixture.componentInstance.notifications()[0].read_at).not.toBeNull();
  });

  // Vérifie la confirmation de suppression et le rafraîchissement des listes côté administrateur.
  it('requires confirmation before deleting another user', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const admin: AdminUser = {
      id: 1, username: 'admin', email: 'admin@example.test', role: 'admin', created_at: '', ticket_count: 0,
    };
    const member: AdminUser = {
      id: 2, username: 'member', email: 'member@example.test', role: 'user', created_at: '', ticket_count: 1,
    };
    TestBed.inject(AuthService).currentUser.set(admin);
    const service = TestBed.inject(TicketService);
    vi.spyOn(service, 'listAdminUsers').mockResolvedValueOnce([admin, member]).mockResolvedValue([admin]);
    vi.spyOn(service, 'list').mockResolvedValue([]);
    vi.spyOn(service, 'listUsers').mockResolvedValue([{ id: 1, username: 'admin' }]);
    const remove = vi.spyOn(service, 'deleteUser').mockResolvedValue();
    await fixture.componentInstance.showAdmin();
    fixture.detectChanges();
    const dialog = fixture.nativeElement.querySelector('dialog') as HTMLDialogElement;
    dialog.showModal = vi.fn();
    expect(fixture.nativeElement.querySelectorAll('.admin-table .button-danger').length).toBe(1);
    const cancelled = fixture.componentInstance.deleteUser(member);
    fixture.detectChanges();
    expect(dialog.textContent).toContain('irréversible');
    expect(dialog.textContent).toContain('member');
    expect(remove).not.toHaveBeenCalled();
    dialog.returnValue = '';
    dialog.dispatchEvent(new Event('close'));
    await cancelled;
    expect(remove).not.toHaveBeenCalled();

    const confirmed = fixture.componentInstance.deleteUser(member);
    fixture.detectChanges();
    dialog.returnValue = 'confirm';
    dialog.dispatchEvent(new Event('close'));
    await confirmed;
    fixture.detectChanges();
    expect(remove).toHaveBeenCalledWith(2);
    expect(fixture.componentInstance.adminUsers()).toEqual([admin]);
    expect(fixture.nativeElement.querySelectorAll('.admin-table .button-danger').length).toBe(0);
  });

  // Vérifie qu'une ancienne assignation à triage-check reste visible sans rendre le compte sélectionnable.
  it('preserves an existing triage assignment while editing', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    TestBed.inject(AuthService).currentUser.set({
      id: 2, username: 'owner', email: 'owner@example.test', role: 'dev', created_at: '',
    });
    const ticket: Ticket = {
      id: 12, title: 'Issue', description: '', status: 'open', priority: 'medium',
      user_id: 4, created_by: 2, created_at: '2026-01-01T00:00:00Z', updated_at: '2026-01-01T00:00:00Z',
      assigned_username: 'triage-check', creator_username: 'owner', ai_suggested_priority: null,
      ai_urgency: null, ai_category: null, ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    fixture.componentInstance.tickets.set([ticket]);
    fixture.componentInstance.showTickets();
    fixture.componentInstance.beginEdit(ticket);
    fixture.detectChanges();

    const options = fixture.nativeElement.querySelectorAll('.edit-fields select option:disabled') as NodeListOf<HTMLOptionElement>;
    expect(Array.from(options).some((option) => option.textContent?.includes('triage-check'))).toBe(true);
    expect(fixture.componentInstance.editDraft.userId).toBe('4');
  });

  it('hides workflow controls from a plain user', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    TestBed.inject(AuthService).currentUser.set({
      id: 2, username: 'owner', email: 'owner@example.test', role: 'user', created_at: '',
    });
    const ticket: Ticket = {
      id: 12, title: 'Issue', description: '', status: 'open', priority: 'medium',
      user_id: 3, created_by: 2, created_at: '', updated_at: '', assigned_username: 'dev',
      creator_username: 'owner', ai_suggested_priority: null, ai_urgency: null, ai_category: null,
      ai_rationale: null, ai_confidence: null, triage_state: 'unavailable',
      deleted_at: null, deleted_by: null, deleted_by_username: null,
    };
    const app = fixture.componentInstance;
    app.tickets.set([ticket]);
    app.showTickets();
    fixture.detectChanges();
    const row = fixture.nativeElement.querySelector('.ticket-row').textContent;
    expect(row).not.toContain('Démarrer');
    expect(row).not.toContain('Fermer');
    expect(fixture.nativeElement.querySelector('select[name="newAssignee"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('input[type="file"]')).toBeTruthy();
  });
});
