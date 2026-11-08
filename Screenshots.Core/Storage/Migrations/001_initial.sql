-- Folders the user asked us to watch, and the screenshot files found in them.

CREATE TABLE folders (
    id       INTEGER PRIMARY KEY,
    path     TEXT    NOT NULL UNIQUE,
    added_at INTEGER NOT NULL           -- Unix seconds, UTC
);

CREATE TABLE images (
    id        INTEGER PRIMARY KEY,
    folder_id INTEGER NOT NULL REFERENCES folders(id) ON DELETE CASCADE,
    path      TEXT    NOT NULL UNIQUE,
    size      INTEGER NOT NULL,         -- bytes
    mtime     INTEGER NOT NULL          -- last write time; with size it tells the scanner a file changed
);

CREATE INDEX ix_images_folder_id ON images(folder_id);
