BEGIN;

SET LOCAL ROLE ticket_manager_app;

INSERT INTO users (username, email, role) VALUES
  ('history-admin', 'history-admin@example.test', 'admin'),
  ('history-owner', 'history-owner@example.test', 'user');

SELECT set_config('ticket_manager.actor_id', (SELECT id::text FROM users WHERE username = 'history-admin'), true);

INSERT INTO tickets (title, description, created_by, user_id)
SELECT 'History test', 'Original', owner.id, owner.id
FROM users owner WHERE owner.username = 'history-owner';

UPDATE tickets SET description = 'Changed', status = 'progress' WHERE title = 'History test';
UPDATE tickets SET updated_at = clock_timestamp() WHERE title = 'History test';

DO $$
DECLARE
  ticket INTEGER := (SELECT id FROM tickets WHERE title = 'History test');
  admin INTEGER := (SELECT id FROM users WHERE username = 'history-admin');
BEGIN
  IF (SELECT count(*) FROM ticket_history WHERE ticket_id = ticket) <> 2 THEN
    RAISE EXCEPTION 'Creation, update, and no-op history count is incorrect';
  END IF;
  IF NOT EXISTS (
    SELECT 1 FROM ticket_history WHERE ticket_id = ticket AND action = 'created'
      AND actor_id = admin AND actor_username = 'history-admin'
      AND changes->'title'->>'new' = 'History test'
  ) THEN
    RAISE EXCEPTION 'Creation event is missing or incorrect';
  END IF;
  IF NOT EXISTS (
    SELECT 1 FROM ticket_history WHERE ticket_id = ticket AND action = 'updated'
      AND changes->'status'->>'old' = 'open' AND changes->'status'->>'new' = 'progress'
      AND changes->'description'->>'old' = 'Original' AND changes->'description'->>'new' = 'Changed'
  ) THEN
    RAISE EXCEPTION 'Update event is missing or incorrect';
  END IF;
END $$;

SAVEPOINT before_rollback;
UPDATE tickets SET status = 'closed' WHERE title = 'History test';
ROLLBACK TO SAVEPOINT before_rollback;

DO $$
BEGIN
  IF (SELECT count(*) FROM ticket_history) <> 2 THEN
    RAISE EXCEPTION 'Rolled-back update left a history entry';
  END IF;
END $$;

UPDATE tickets SET deleted_at = clock_timestamp(),
  deleted_by = (SELECT id FROM users WHERE username = 'history-admin')
WHERE title = 'History test';

DELETE FROM users WHERE username = 'history-owner';

DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM ticket_history WHERE action = 'deleted' AND actor_username = 'history-admin') THEN
    RAISE EXCEPTION 'Deletion event is missing';
  END IF;
  IF NOT EXISTS (
    SELECT 1 FROM ticket_history WHERE action = 'updated' AND actor_username = 'history-admin'
      AND changes->'user_id'->'old' <> 'null'::jsonb AND changes->'user_id'->'new' = 'null'::jsonb
  ) THEN
    RAISE EXCEPTION 'Automatic unassignment was not recorded';
  END IF;
END $$;

SELECT set_config('ticket_manager.actor_id', '', true);
UPDATE tickets SET triage_state = 'unavailable' WHERE title = 'History test';

DO $$
BEGIN
  IF NOT EXISTS (
    SELECT 1 FROM ticket_history WHERE actor_id IS NULL AND actor_username IS NULL
      AND changes->'triage_state'->>'new' = 'unavailable'
  ) THEN
    RAISE EXCEPTION 'System change was not recorded';
  END IF;
END $$;

ROLLBACK;
