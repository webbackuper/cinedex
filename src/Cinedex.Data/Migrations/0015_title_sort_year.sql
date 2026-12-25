-- Tri par titre : sort_title puis l'année, dans un seul index. Avec ix_title_sort seul, SQLite triait encore
-- le second terme dans un arbre temporaire à chaque affichage de la liste (16 ms à 12 000 titres, 150 ms à
-- 50 000, mesurés sur la requête de tri seule) ; avec cet index, le tri se lit directement (3 et 14 ms).
-- ix_title_sort reste : ORDER BY sort_title, id s'en sert entièrement.
CREATE INDEX ix_title_sort_year ON title (sort_title, year);
