-- Contrôle d'intégrité des vidéos : le dernier résultat de chaque fichier, avec la taille et la date
-- du fichier au moment du contrôle, pour ne pas recontrôler un fichier inchangé.
ALTER TABLE media_file ADD COLUMN integrity_status TEXT;      -- ok, empty, truncated, unreadable, errors
ALTER TABLE media_file ADD COLUMN integrity_level TEXT;       -- quick (en-têtes), full (décodage complet)
ALTER TABLE media_file ADD COLUMN integrity_detail TEXT;      -- message de l'outil, court
ALTER TABLE media_file ADD COLUMN integrity_checked_at TEXT;  -- UTC
ALTER TABLE media_file ADD COLUMN integrity_size INTEGER;     -- taille du fichier contrôlé
ALTER TABLE media_file ADD COLUMN integrity_mtime TEXT;       -- date de modification du fichier contrôlé (UTC)

-- Pas d'index dédié : le filtre « Fichiers en défaut » part du titre et suit les index existants
-- (ix_copy_title, ix_media_file_copy, ix_season_title, ix_episode_season, ix_media_file_episode).
