-- Annulation des opérations en masse (édition groupée, suppression, « vu », favoris, listes, mise à jour TMDb).
-- Avant l'opération, les lignes de chaque titre touché (fiche, genres, exemplaires, fichiers, pistes,
-- visionnages, génériques, images liées, saisons…) sont copiées en JSON ; après, seule l'empreinte de l'état
-- obtenu est gardée. L'annulation remet les lignes d'avant si l'état actuel a encore cette empreinte : une
-- modification plus récente des mêmes titres la fait refuser. Les 10 dernières opérations sont gardées.
-- Les lignes que l'opération a créées ailleurs (étiquette, liste, personne, image…) et que plus rien n'utilise
-- après l'annulation sont retirées : parents garde, par table, le plus grand rowid avant et après l'opération.
-- Base seulement : fichiers déplacés, NFO écrits et fichiers d'images téléchargés ne sont pas défaits.
CREATE TABLE undo_batch (
    id          INTEGER PRIMARY KEY,
    created_at  TEXT    NOT NULL,
    label       TEXT    NOT NULL,
    title_count INTEGER NOT NULL,
    parents     TEXT    NOT NULL DEFAULT '{}'
);

CREATE TABLE undo_title (
    batch_id    INTEGER NOT NULL REFERENCES undo_batch(id) ON DELETE CASCADE,
    title_id    INTEGER NOT NULL,
    before      TEXT,               -- lignes d'avant en JSON ; NULL si le titre n'existait pas
    after_hash  TEXT,               -- empreinte de l'état après l'opération ; NULL si le titre n'existe plus
    PRIMARY KEY (batch_id, title_id)
);
