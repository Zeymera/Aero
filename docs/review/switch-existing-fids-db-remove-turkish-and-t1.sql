-- (The FIDS tables are in the schemas metadata and ops since migration FidsSchemas; the names below are qualified. These statements write no audit rows.)
-- Optional clean-up of an EXISTING FIDS tenant database after the switch to the fictional airport ZMA.
-- NOT run by anything. (Turkish was removed from the built-in languages on 18 Dec and is built in again; see the end of this file.) Review, back up, and run by hand against one FIDS database (psql -1 -f this-file).
--
-- The seeders only add (languages, texts) or add and correct by name (display clients); they never delete.
-- A database seeded before the earlier switch therefore still holds the Turkish language and the T1_* display clients.
-- A fresh ZMA database never gets them, so this file is only for a database you keep.
--
-- Not covered: settings that name 'tr' (the default language and the language rotation, FidsSetting rows).
-- Look at them first:  SELECT "Key", "Value" FROM ops."FidsSetting" WHERE "Value" ILIKE '%tr%';  and reset them to English.

BEGIN;

-- Screens that use the Turkish language must be pointed elsewhere first.
UPDATE metadata."DisplayClient" SET "Language" = NULL WHERE "Language" = 'tr';

DELETE FROM metadata."ScreenTranslation" WHERE "LanguageCode" = 'tr';
DELETE FROM metadata."ScreenLanguage" WHERE "Code" = 'tr';

-- Only the seeded T1 screens; a screen the admin made or renamed is not touched.
DELETE FROM metadata."DisplayClient" WHERE "Name" LIKE 'T1\_%';

-- Turkish is a built-in language again (Aero.Fids.Migrations/Seeders/BuiltInLanguages.cs). The seeder remembers what it already seeded
-- (FidsSetting "Display.SeededTexts"): a database that was seeded with Turkish has "tr" and "tr/<KEY>" in that list, so after this script
-- the seeder treats Turkish as removed by an admin and does NOT add it back. To get it back, also delete "tr" and the "tr/..." entries
-- from that setting; a database that never had Turkish gets it on the next migration run.
COMMIT;
