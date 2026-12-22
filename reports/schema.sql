CREATE TABLE IF NOT EXISTS reports (
  id INTEGER PRIMARY KEY,
  received INTEGER NOT NULL,
  install TEXT NOT NULL,
  kind TEXT NOT NULL,
  app TEXT NOT NULL,
  version TEXT NOT NULL,
  device TEXT NOT NULL,
  body TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS reports_received ON reports (received, kind);
CREATE INDEX IF NOT EXISTS reports_install ON reports (install, received);
CREATE TABLE IF NOT EXISTS days (day TEXT PRIMARY KEY, reports INTEGER NOT NULL, bytes INTEGER NOT NULL);
