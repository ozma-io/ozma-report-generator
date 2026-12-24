# Report template REST API

Access to report schemas and templates for scripts and tools. It works with the same data as the admin UI,
but uses JSON and an OzmaDB token instead of OIDC redirects.

## Authentication

Every request needs an OzmaDB access token:

```
Authorization: Bearer <ozmadb access token>
```

The report generator has no permissions of its own. It calls `/permissions` of the OzmaDB instance and requires
`is_root`. Requests with the cookie of an admin UI session work too.

The base URL depends on the deployment. Usually the report generator is next to OzmaDB:

```
https://<host>/report-generator/
```

## Errors

All errors are JSON:

```json
{"error": "forbidden", "message": "User has no admin rights for instance main"}
```

| Status | `error` | When |
|---|---|---|
| 401 | `unauthorized` | no token, or the token is invalid or expired |
| 403 | `forbidden` | the user is not an administrator of the instance |
| 404 | `not_found` | no such instance, schema, template or query |
| 400 | `bad_request` | invalid ODT, malformed request or missing fields, duplicate name |
| 502 | `bad_gateway` | OzmaDB is unavailable or returned an unexpected status |
| 500 | `internal` | anything else |

## Instances

### GET /api/instances

Returns instances where the caller is an administrator. If `OzmaDBSettings:ForceInstance` is set, only this instance
is checked. Without any rights the list is empty. Instances that fail to answer are skipped. The rights are cached
for a minute.

```bash
curl -s https://ozma.example.com/report-generator/api/instances \
  -H "Authorization: Bearer $TOKEN"
```

```json
{"instances": ["main"]}
```

## Template schemas

### GET /api/{instance}/schemas

```json
[{"id": 7, "name": "fin"}, {"id": 8, "name": "hr"}]
```

### POST /api/{instance}/schemas

Body: `{"name": "ops"}`. Spaces, slashes and double underscores are removed from the name.

```bash
curl -s -X POST https://ozma.example.com/report-generator/api/main/schemas \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"name": "ops"}'
```

```json
{"id": 9, "name": "ops"}
```

If the instance is not registered in the report generator database yet, it is registered here, like the admin UI does
when it is first opened. A duplicate name returns 400 `bad_request`.

### DELETE /api/{instance}/schemas/{id}

Deletes the schema with all its templates. The response is an empty 200.

## Templates

### GET /api/{instance}/templates?schema=fin

`schema` is optional.

```json
[
  {"id": 12, "schemaId": 7, "schemaName": "fin", "name": "invoice", "queryCount": 2}
]
```

### GET /api/{instance}/templates/{id}

Template metadata with query texts.

```json
{
  "id": 12,
  "name": "invoice",
  "schemaId": 7,
  "schemaName": "fin",
  "queries": [
    {"id": 45, "name": "hdr", "type": "SingleRow", "queryText": "{ $id int }: select num as number from public.inv"},
    {"id": 46, "name": "rows", "type": "ManyRows", "queryText": "select s as sum from public.lines"}
  ]
}
```

Query types: `SingleValue`, `SingleRow`, `ManyRows`.

### GET /api/{instance}/templates/{id}/file

Returns the ODT with its `<query>` blocks. Documents are stored without queries, and the blocks are added back at
the end of the document, not at their original positions.

```bash
curl -s https://ozma.example.com/report-generator/api/main/templates/12/file \
  -H "Authorization: Bearer $TOKEN" -o invoice.odt
```

### POST /api/{instance}/templates

`multipart/form-data`: `schemaName`, `name`, `file`.

```bash
curl -s -X POST https://ozma.example.com/report-generator/api/main/templates \
  -H "Authorization: Bearer $TOKEN" \
  -F schemaName=fin -F name=invoice -F file=@invoice.odt
```

```json
{"id": 12, "schemaId": 7, "schemaName": "fin", "name": "invoice", "queryCount": 2}
```

Template names are unique in a schema, a duplicate returns 400 `bad_request`. An invalid ODT also returns 400 with
the parsing error.

### PUT /api/{instance}/templates/{id}/file

`multipart/form-data`: `file`. Replaces the document and reads all queries from it again.
The previous version is not kept.

### DELETE /api/{instance}/templates/{id}

Deletes the template with its queries. The response is an empty 200.

## Template queries

### PUT /api/{instance}/templates/{id}/queries/{queryId}

Changes the text of one query without touching the ODT.

```bash
curl -s -X PUT https://ozma.example.com/report-generator/api/main/templates/12/queries/45 \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"queryText": "{ $id int }: select num as number from public.invoices"}'
```

```json
{"id": 45, "name": "hdr", "type": "SingleRow", "queryText": "{ $id int }: select num as number from public.invoices"}
```

Only the text can be changed. Expressions like `{{name.field}}` in the document depend on the name and the type.
The text can't contain `</query>`: it would end the query block in a downloaded document.

## Analysis

### POST /api/{instance}/templates/{id}/analyze

Parses the template without running queries and reports queries, expressions and problems.

```json
{
  "templateId": 12,
  "schemaName": "fin",
  "name": "invoice",
  "queries": [
    {
      "name": "rows",
      "type": "ManyRows",
      "kind": "funql",
      "namedView": null,
      "parameters": ["id"],
      "queryText": "{ $id int }: select s as sum from public.lines"
    },
    {
      "name": "header",
      "type": "SingleRow",
      "kind": "namedView",
      "namedView": {"schema": "fin", "name": "invoice_header"},
      "parameters": [],
      "queryText": "/views/fin/invoice_header"
    }
  ],
  "expressions": [
    {"queryName": "rows", "impliedType": "ManyRows", "subQueryName": "row", "fields": ["sum"]},
    {"queryName": "header", "impliedType": "SingleRow", "subQueryName": null, "fields": ["number"]}
  ],
  "findings": [
    {
      "severity": "error",
      "code": "unknown_query",
      "queryName": "totals",
      "field": null,
      "message": "Expression references query 'totals' which is not defined in the template"
    }
  ]
}
```

Finding codes:

| Code | Severity | Condition |
|---|---|---|
| `unknown_query` | error | an expression refers to a query that is not in the template |
| `query_type_mismatch` | error | the query type does not match its usage (`ManyRows` without a loop, or the other way round) |
| `unused_query` | warning | no expression uses the query |
| `no_expressions` | error | the template has no `{{ }}` expressions |
| `duplicate_query_name` | error | two queries have the same name |

Column names are not checked, because this requires running the queries.

## Generation

Reports are generated by the existing route:

```
GET /api/{instance}/{schema}/{template}/generate/{fileName}.{format}
```

Formats: `odt`, `pdf`, `html`, `txt`. Report parameters go to the query string. `txt` is handy for checking a template
after a change:

```bash
curl -s "https://ozma.example.com/report-generator/api/main/fin/invoice/generate/preview.txt?id=42" \
  -H "Authorization: Bearer $TOKEN"
```
