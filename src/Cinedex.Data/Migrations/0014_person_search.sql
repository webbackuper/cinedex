-- Recherche dans le générique sans casse ni accents : « Penelope » trouve « Penélope Cruz », « bjork » trouve
-- « Björk ». Le LIKE natif de SQLite ne replie la casse que pour les lettres latines sans accent, et ne retire
-- jamais les accents. Un index plein texte en trigrammes (sous-chaînes de 3 caractères) cherche n'importe quel
-- morceau du nom, comme le faisait LIKE '%…%', et sans parcourir toute la table des personnes.
-- Un texte de moins de 3 caractères ne peut pas s'y chercher : la recherche garde alors le LIKE.

CREATE VIRTUAL TABLE person_fts USING fts5 (
    name,
    content = 'person', content_rowid = 'id', tokenize = 'trigram remove_diacritics 1'
);
INSERT INTO person_fts (person_fts) VALUES ('rebuild');

CREATE TRIGGER trg_person_fts_ai AFTER INSERT ON person BEGIN
    INSERT INTO person_fts (rowid, name) VALUES (new.id, new.name);
END;
CREATE TRIGGER trg_person_fts_ad AFTER DELETE ON person BEGIN
    INSERT INTO person_fts (person_fts, rowid, name) VALUES ('delete', old.id, old.name);
END;
CREATE TRIGGER trg_person_fts_au AFTER UPDATE OF name ON person BEGIN
    INSERT INTO person_fts (person_fts, rowid, name) VALUES ('delete', old.id, old.name);
    INSERT INTO person_fts (rowid, name) VALUES (new.id, new.name);
END;
