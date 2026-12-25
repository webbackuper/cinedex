-- Tri naturel (FON-07) : les nombres de la clé de tri sont complétés par des zéros (« ROCKY 000002 » avant
-- « ROCKY 000010 »). Les clés existantes sont recalculées par la fonction de Cinedex (voir Migrator) ; seules
-- celles qui changent sont réécrites, et les index de tri suivent dans la même transaction.
UPDATE title SET sort_title = cinedex_sort_key(title) WHERE sort_title IS NOT cinedex_sort_key(title);
UPDATE collection SET sort_key = cinedex_sort_key(name) WHERE sort_key IS NOT cinedex_sort_key(name);
