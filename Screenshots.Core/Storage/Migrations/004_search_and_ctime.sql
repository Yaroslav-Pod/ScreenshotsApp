-- The search index, the file creation time, and two indexes for the lists and counts the screens show.

-- File creation time, Unix milliseconds UTC (the pair of mtime). NULL until the metadata stage has read it.
ALTER TABLE images ADD COLUMN ctime INTEGER;

-- One row per screenshot: its words and their stems at the same positions, separated by one space.
-- An unclear word stores two stems as "a|b". Rebuilt from ocr_lines whenever the text analyzer changes.
-- The apostrophe inside a stem is U+02BC, which the FTS5 tokenizer treats as a letter.
CREATE TABLE search_text (
    image_id INTEGER PRIMARY KEY REFERENCES images(id) ON DELETE CASCADE,
    words    TEXT NOT NULL,
    stems    TEXT NOT NULL
);

-- The bag of stems used to find candidates. rowid is the image id. remove_diacritics 0 keeps й and ї apart
-- from и and і; tokenchars keeps "c#" and "c++" as single tokens.
CREATE VIRTUAL TABLE search_fts USING fts5(
    stems,
    tokenize = "unicode61 remove_diacritics 0 tokenchars '#+'"
);

-- An FTS5 table has no foreign keys, so its row goes away with the search_text row (which the cascade
-- from images deletes).
CREATE TRIGGER search_text_ad AFTER DELETE ON search_text
BEGIN
    DELETE FROM search_fts WHERE rowid = old.image_id;
END;

-- Progress counts and the failed count: "how many rows of this stage have this status".
CREATE INDEX ix_image_stage_stage_status ON image_stage(stage, status);

-- Newest first, the order of the gallery.
CREATE INDEX ix_images_mtime ON images(mtime DESC, id DESC);
