-- Graxify accounts: sign-in codes by email, sessions, follows (mutuals) and each user's shared taste for Blends.
CREATE TABLE users (
  id TEXT PRIMARY KEY,
  email TEXT NOT NULL UNIQUE,
  handle TEXT NOT NULL UNIQUE,
  name TEXT NOT NULL,
  taste TEXT NOT NULL DEFAULT '[]',
  created INTEGER NOT NULL
);
CREATE TABLE codes (
  email TEXT PRIMARY KEY,
  hash TEXT NOT NULL,
  expires INTEGER NOT NULL,
  attempts INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE code_log (key TEXT NOT NULL, created INTEGER NOT NULL);
CREATE INDEX code_log_key ON code_log (key, created);
CREATE TABLE sessions (
  token TEXT PRIMARY KEY,
  user_id TEXT NOT NULL,
  created INTEGER NOT NULL,
  used INTEGER NOT NULL
);
CREATE INDEX sessions_user ON sessions (user_id);
CREATE TABLE follows (
  follower TEXT NOT NULL,
  followee TEXT NOT NULL,
  created INTEGER NOT NULL,
  PRIMARY KEY (follower, followee)
);
CREATE INDEX follows_followee ON follows (followee);
