# Lookup lists (číselníky)

One Squidex schema per list (`*.schema.json`) with its starter entries (`*.seed.json`, or `*.csv` for
long lists). `deploy/import-squidex.ps1` creates the schemas and imports the entries while a list is
empty. See [docs/structures.md](../../docs/structures.md#lookup-lists-číselníky).

`lookup-postal-codes.csv`: Czech postal codes from the GeoNames postal code export
(https://download.geonames.org/export/zip/CZ.zip), © GeoNames, licensed under CC BY 4.0
(https://creativecommons.org/licenses/by/4.0/). Converted to `code;description;district;region`.
