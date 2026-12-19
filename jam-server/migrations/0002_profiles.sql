-- Profiles like other music apps: a photo, whether others see your followers and following, playlists you
-- show on your profile, and a backup of your library (playlists, favorites, listening history) for a new device.
ALTER TABLE users ADD COLUMN photo INTEGER;                        -- when the photo last changed, or NULL
ALTER TABLE users ADD COLUMN show_follows INTEGER NOT NULL DEFAULT 1;
CREATE TABLE photos (
  user_id TEXT PRIMARY KEY,
  type TEXT NOT NULL,
  data BLOB NOT NULL
);
CREATE TABLE backups (
  user_id TEXT PRIMARY KEY,
  data TEXT NOT NULL,
  updated INTEGER NOT NULL
);
CREATE TABLE shared_playlists (
  user_id TEXT NOT NULL,
  id TEXT NOT NULL,
  name TEXT NOT NULL,
  songs TEXT NOT NULL,
  position INTEGER NOT NULL,
  PRIMARY KEY (user_id, id)
);
