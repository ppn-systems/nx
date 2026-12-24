-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Makes numbers, addresses, file names and accented words with digits findable. This REWRITES the message table: search_tsv
-- is a stored generated column and is dropped and added again. ix_message_fts is not created again: under forced row
-- security the runtime role cannot use it (the match operator is not leakproof), and every insert paid for it.

-- The one folding of body and query: unaccented, and every run of anything but letters and digits becomes one space.
CREATE OR REPLACE FUNCTION nx_search_fold(text) RETURNS text
    LANGUAGE sql IMMUTABLE PARALLEL SAFE STRICT
    RETURN btrim(regexp_replace(nx_unaccent($1), '[^[:alnum:]]+', ' ', 'g'));

-- The parts of one typed word follow each other, the last one as a prefix, or the word is written without its punctuation
-- ("e-mail" finds "email"); all words must match. A number typed with separators also matches its joined form. Only letters
-- and digits reach to_tsquery; without any the result is NULL.
CREATE OR REPLACE FUNCTION nx_search_query(text) RETURNS tsquery
    LANGUAGE sql IMMUTABLE PARALLEL SAFE STRICT
    RETURN (
        SELECT to_tsquery('nx_vi'::regconfig,
                   CASE
                       WHEN nx_unaccent($1) ~ '^\s*\+?[0-9]+([ .,/-]+[0-9]+)+\s*$'
                       THEN '(' || string_agg(w.term, ' & ') || ') | ' || regexp_replace(nx_unaccent($1), '[^0-9]+', '', 'g') || ':*'
                       ELSE string_agg(w.term, ' & ')
                   END)
        FROM (SELECT '(' || replace(f.folded, ' ', ' <-> ') || ':*'
                         || CASE WHEN strpos(f.folded, ' ') > 0 THEN ' | ' || replace(f.folded, ' ', '') || ':*' ELSE '' END
                         || ')' AS term
              FROM (SELECT nx_search_fold(raw.part) AS folded FROM regexp_split_to_table($1, '\s+') AS raw(part)) f
              WHERE f.folded <> '') w);

GRANT EXECUTE ON FUNCTION nx_search_fold(text) TO nx_app;
GRANT EXECUTE ON FUNCTION nx_search_query(text) TO nx_app;

DROP INDEX IF EXISTS ix_message_fts;
ALTER TABLE message DROP COLUMN IF EXISTS search_tsv;

-- Two vectors. The first is the folded body. The second removes the separators between two digits, so that written forms of
-- one number meet, and splits a letter from the digit after it ("v1.2.3" holds 123). The lexeme '.' between them, which no
-- query can name, keeps a phrase from running out of one into the other. A tombstoned (NULL) body gives a NULL vector.
ALTER TABLE message ADD COLUMN search_tsv tsvector GENERATED ALWAYS AS (
    to_tsvector('nx_vi'::regconfig, nx_search_fold(body))
    || '.:1'::tsvector
    || to_tsvector('nx_vi'::regconfig, regexp_replace(
           nx_search_fold(regexp_replace(nx_unaccent(body), '(?<=[0-9])[ .,/-]+(?=[0-9])', '', 'g')),
           '([[:alpha:]])([0-9])', '\1 \2', 'g'))
) STORED;
