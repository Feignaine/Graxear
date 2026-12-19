-- What friends are listening to, the top artists shown on a profile, and playlists made together.
ALTER TABLE users ADD COLUMN show_activity INTEGER NOT NULL DEFAULT 1;
ALTER TABLE users ADD COLUMN now_song TEXT;                        -- JSON of the song playing, or NULL
ALTER TABLE users ADD COLUMN now_at INTEGER;                       -- when it was sent (ms)
ALTER TABLE users ADD COLUMN stats TEXT;                           -- JSON: top artists this month, minutes
CREATE TABLE collabs (
  id TEXT PRIMARY KEY,
  owner TEXT NOT NULL,
  name TEXT NOT NULL,
  songs TEXT NOT NULL DEFAULT '[]',
  created INTEGER NOT NULL,
  updated INTEGER NOT NULL
);
CREATE TABLE collab_members (
  collab_id TEXT NOT NULL,
  user_id TEXT NOT NULL,
  added INTEGER NOT NULL,
  PRIMARY KEY (collab_id, user_id)
);
CREATE INDEX collab_members_user ON collab_members (user_id);
