-- The text lines the OCR engine read from each screenshot. This table is the source of truth for the
-- detail page and for rebuilding anything derived from the text without reading the image again.

CREATE TABLE ocr_lines (
    image_id INTEGER NOT NULL REFERENCES images(id) ON DELETE CASCADE,
    line_no  INTEGER NOT NULL,                     -- 0-based position in reading order
    text     TEXT    NOT NULL,
    x        INTEGER NOT NULL,                     -- the line's box, in pixels of the original image
    y        INTEGER NOT NULL,
    w        INTEGER NOT NULL,
    h        INTEGER NOT NULL,
    score    REAL    NOT NULL,                     -- recognizer confidence, 0 to 1
    engine   TEXT    NOT NULL,                     -- IOcrEngine.Name and Version, e.g. 'paddle-v5-eslav:1'
    PRIMARY KEY (image_id, line_no)
) WITHOUT ROWID;
