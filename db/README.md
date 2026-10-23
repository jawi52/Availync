# Availync database scripts

- Tables are created by numbered scripts in /schema, run in order: 000, 001, 002...
- A script is NEVER edited after anyone has run it on the shared Azure database.
  To change something, add a new script (e.g. 007_add_rating_column.sql).
- Seed/test data goes in /seed.
- Every script ends by recording itself in the SchemaScripts table.
- After running a script on Azure, tell the group in chat.
- Scripts are run in SSMS, connected to the Azure server.
