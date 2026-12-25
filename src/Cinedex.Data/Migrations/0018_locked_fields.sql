-- Verrou par champ (FON-06) : les champs corrigés à la main ne sont plus remplacés par les mises à jour
-- (TMDb, .nfo), même si la fiche entière n'est pas verrouillée (is_locked). Masque de bits :
-- 1 titre (et titre original), 2 synopsis (et accroche), 4 affiche, 8 genres.
-- Ajout d'une colonne à valeur par défaut constante : SQLite ne réécrit pas la table.
ALTER TABLE title ADD COLUMN locked_fields INTEGER NOT NULL DEFAULT 0;
