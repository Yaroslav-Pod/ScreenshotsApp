-- What the background stages learn about each screenshot, and the queue that tracks their work.

-- Filled by the metadata and thumbnail stages; NULL until the stage has run.
ALTER TABLE images ADD COLUMN width      INTEGER;   -- pixels
ALTER TABLE images ADD COLUMN height     INTEGER;   -- pixels
ALTER TABLE images ADD COLUMN thumb_path TEXT;      -- full path of the thumbnail file

-- One row per (screenshot, stage). A screenshot with no row has not been touched by that stage yet,
-- so scanning never has to insert queue rows.
CREATE TABLE image_stage (
    image_id   INTEGER NOT NULL REFERENCES images(id) ON DELETE CASCADE,
    stage      TEXT    NOT NULL,                   -- stage name, e.g. 'thumbnail'
    version    INTEGER NOT NULL,                   -- stage version that produced (or is producing) the output
    status     INTEGER NOT NULL,                   -- 0 Pending, 1 Processing, 2 Done, 3 Failed, 4 Unavailable
    attempts   INTEGER NOT NULL DEFAULT 0,         -- failures so far for this version
    last_error TEXT,
    updated_at INTEGER NOT NULL,                   -- Unix seconds, UTC
    PRIMARY KEY (image_id, stage)
) WITHOUT ROWID;
