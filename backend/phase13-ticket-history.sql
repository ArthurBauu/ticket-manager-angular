BEGIN;

CREATE TABLE IF NOT EXISTS ticket_history (
  id BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  ticket_id INTEGER NOT NULL REFERENCES tickets(id),
  occurred_at TIMESTAMPTZ NOT NULL DEFAULT clock_timestamp(),
  actor_id INTEGER,
  actor_username VARCHAR(50),
  action VARCHAR(20) NOT NULL,
  changes JSONB NOT NULL
);

CREATE INDEX IF NOT EXISTS ticket_history_ticket_id_idx ON ticket_history(ticket_id, id);

GRANT SELECT, INSERT ON TABLE ticket_history TO ticket_manager_app;
GRANT USAGE, SELECT ON SEQUENCE ticket_history_id_seq TO ticket_manager_app;

CREATE OR REPLACE FUNCTION record_ticket_history() RETURNS trigger AS $$
DECLARE
  old_values JSONB;
  new_values JSONB;
  differences JSONB;
  actor INTEGER;
  username VARCHAR(50);
  event_action TEXT;
BEGIN
  new_values := to_jsonb(NEW) - ARRAY['id', 'created_at', 'updated_at'];
  old_values := CASE WHEN TG_OP = 'INSERT' THEN '{}'::jsonb
                     ELSE to_jsonb(OLD) - ARRAY['id', 'created_at', 'updated_at'] END;

  SELECT jsonb_object_agg(key, jsonb_build_object('old', old_values -> key, 'new', value))
    INTO differences
    FROM jsonb_each(new_values)
    WHERE TG_OP = 'INSERT' OR old_values -> key IS DISTINCT FROM value;

  IF differences IS NULL THEN
    RETURN NEW;
  END IF;

  actor := NULLIF(current_setting('ticket_manager.actor_id', true), '')::integer;
  IF actor IS NOT NULL THEN
    SELECT users.username INTO username FROM users WHERE users.id = actor;
  END IF;
  event_action := CASE WHEN TG_OP = 'INSERT' THEN 'created'
                       WHEN OLD.deleted_at IS NULL AND NEW.deleted_at IS NOT NULL THEN 'deleted'
                       ELSE 'updated' END;

  INSERT INTO ticket_history(ticket_id, actor_id, actor_username, action, changes)
  VALUES (NEW.id, actor, username, event_action, differences);
  RETURN NEW;
END;
$$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS tickets_history_trigger ON tickets;
CREATE TRIGGER tickets_history_trigger AFTER INSERT OR UPDATE ON tickets
FOR EACH ROW EXECUTE FUNCTION record_ticket_history();

COMMIT;
