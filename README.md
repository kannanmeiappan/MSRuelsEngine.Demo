# RulesEngine Studio

RulesEngine Studio is a local visual editor for reusable rules and workflows. Build conditions, group them with AND or OR, validate a workflow, and test it against sample JSON. The seeded Purchase Approval workflow returns routing recommendations.

## Run locally

Install the .NET 10 SDK and use a current browser. NuGet access is required for the initial restore.

~~~sh
dotnet restore MSRulesEngine.Demo.slnx
dotnet run --project MSRulesEngine.Demo.csproj --launch-profile http
~~~

Open [localhost:5210](http://localhost:5210/). The first run creates the JSON store and seeds the Purchase Approval examples. To use a separate store, set the configuration key `Studio:StoragePath` or the environment variable `Studio__StoragePath`. Relative paths resolve from the application content root.

## Workspace walkthrough

1. Select **Purchase Approval** or use **+** next to **Workflows**. Open **Workflow settings** to edit the name and description or delete a saved workflow.
2. Select a rule in the library or on the canvas. Edit its messages and conditions in **Properties**. Use **Convert to group** and select **ALL · AND** or **ANY · OR** to combine comparisons. **Save rule** updates the reusable rule in every workflow that references it.
3. Drag a rule from the library onto the canvas to attach it. Drag a card to either side of another card to reorder it, or use the move controls in **Properties**. **Add rule** also attaches a library rule or creates a new one. Save the workflow to persist its associations and card order.
4. Select **Validate** to see workflow issues and **Rules JSON** to inspect the generated Microsoft RulesEngine definition. Validation and test runs include unsaved workflow changes and edits to associated saved rules. Create a new rule before including it in a workflow.
5. Open **Sample Data** to inspect or copy the current test input. Use **Edit sample** to update it in the test panel, then select **Run test**. **Use field defaults** fills in starter values from the attached rules. Matching nodes turn green. Select a result row to see its details in **Properties**.
6. Use **Save workflow** to save its metadata and association list. Use **Save rule** for each reusable rule you edited.
7. Open **Test cases** to save a reusable sample, edit its parameters, or load an existing case. Use **Use named groups** to organize the sample into named inputs.

The first visit opens a short tour. Select **?** in the top bar to replay it.
Drag the divider beside the library or above the test panel to resize it. You can also focus a divider and use the arrow keys. Double-click it to reset the size.

Try these Purchase Approval inputs with the case-sensitive field name `Amount`.

| Sample input | Matching outcome |
| --- | --- |
| `{"Amount":800}` | Auto-approve |
| `{"Amount":1000}` | Manager approval required |
| `{"Amount":5000}` | Manager approval required |
| `{"Amount":10000}` | Manager approval required |
| `{"Amount":12000}` | Manager and Finance approval required |

### Finance Manager example

Open **Purchase Approval · Finance Manager** for a six-condition routing rule. It requires all four checks below, plus either capital equipment or a cross-border purchase.

- Purchase amount is greater than 10,000.
- Budget is available.
- At least two vendor quotes were collected.
- The vendor is approved.

Under **Test cases**, load **Finance Manager · Capital equipment** and select **Run test** to see a match. Then run **Finance Manager · Domestic services** to see a miss. Both cases have the same amount, quote count, budget, and vendor approval. Their purchase type differs. Studio adds this example and its two test cases once when opening an older store.

## Architecture and storage

- **Razor Pages and vanilla JavaScript** render and operate the workspace. The test panel and canvas use the same server evaluation response.
- **ASP.NET Core APIs** own definition validation and persistence. A workflow stores an ordered list of rule GUIDs. At evaluation time, each reference expands into a Microsoft RulesEngine `Rule` in a single engine `Workflow`. Each rule evaluates independently, so several rules can match.
- **Microsoft RulesEngine 6.0.1** checks the generated workflow and parses its lambda expressions against declared field types during validation. It evaluates those expressions against named values during test runs. Each input field `FieldName` maps to a parameter named `field_FieldName`. The browser shows results returned by the engine.

The default store is `App_Data/studio.json`. Its root object contains `rules`, `workflows`, and `testCases` arrays. Older stores load with an empty test case library. A saved case has an `id`, a `name`, and an `input` containing its full sample. Cases are reusable across workflows. Each item has a server-assigned GUID in `id`. Appends, updates and deletions write and flush a temporary file before atomically replacing the live file. A single process serializes mutations and checks references in the same transaction. Existing invalid files cause startup to fail so existing data can be recovered. To back up the workspace, copy the JSON store. To restore or point to another store, stop the app first. Use one running Studio process per store.

## API

Send JSON with `Content-Type: application/json`. Omit `id` on creation. On update, omit it or match the route identifier.

| Method and path | Body | Success |
| --- | --- | --- |
| `GET /api/rules` | — | `200` rule array |
| `GET /api/rules/{id}` | — | `200` rule |
| `POST /api/rules` | Rule definition | `201` rule and Location header |
| `PUT /api/rules/{id}` | Full rule definition | `200` updated rule |
| `DELETE /api/rules/{id}` | — | `204` |
| `GET /api/workflows` | — | `200` workflow array |
| `GET /api/workflows/{id}` | — | `200` workflow |
| `POST /api/workflows` | Workflow definition | `201` workflow and Location header |
| `PUT /api/workflows/{id}` | Full workflow definition | `200` updated workflow |
| `DELETE /api/workflows/{id}` | — | `204` |
| `POST /api/workflows/validate` | Workflow definition with optional `ruleOverrides` | `200` validation report |
| `POST /api/workflows/{id}/evaluate` | `{"input":...}` or `{"testCaseId":"..."}` | `200` evaluation report |
| `POST /api/workflows/evaluate` | Draft `workflow` with `input` or `testCaseId` | `200` evaluation report |
| `GET /api/test-cases` | — | `200` test case array |
| `GET /api/test-cases/{id}` | — | `200` test case |
| `POST /api/test-cases` | `{"name":"...","input":...}` | `201` test case and Location header |
| `PUT /api/test-cases/{id}` | Full test case | `200` updated test case |
| `DELETE /api/test-cases/{id}` | — | `204` |

Missing records return `404`. Invalid saves, invalid evaluation inputs and malformed JSON return `400`. Deleting a referenced rule returns `409` with its referencing workflows. Editing a rule in a way that would invalidate a saved workflow also returns `409`. Definition and input issues carry a `code`, `path`, `message`, and, where available, a `ruleId`. An engine error appears on its rule result and in the evaluation report's `errors` array.

### Create a rule and workflow

Send this example to `POST /api/rules`.

~~~json
{
  "name": "Light parcel",
  "description": "A parcel under 50 units of weight",
  "successEvent": "Use standard shipping",
  "errorMessage": "Check heavy parcel routing",
  "condition": { "field": "Weight", "type": "number", "operator": "lt", "value": 50 }
}
~~~

Use the returned rule `id` in a workflow definition. Send the same definition to `POST /api/workflows/validate` to preview it or to `POST /api/workflows` to save it.

~~~json
{
  "name": "Shipping",
  "description": "Select a shipping route",
  "ruleIds": ["b4e32715-549d-4878-9c19-e386ca44e2da"]
}
~~~

A valid report includes `valid: true`, `errors`, `warnings`, and `engineWorkflow`. The latter contains the generated Microsoft RulesEngine workflow object. An empty rule list is valid and returns an `empty_workflow` warning. A missing association produces a report like this.

~~~json
{
  "valid": false,
  "errors": [
    {
      "code": "missing_rule",
      "path": "ruleIds[0]",
      "message": "The referenced rule does not exist.",
      "ruleId": "b4e32715-549d-4878-9c19-e386ca44e2da"
    }
  ],
  "warnings": [],
  "engineWorkflow": null
}
~~~

### Evaluate

Use the workflow ID returned when you save Shipping. Send this body to `POST /api/workflows/{id}/evaluate`.

~~~json
{ "input": { "Weight": 25 } }
~~~

A successful response includes one entry per rule.

~~~json
{
  "workflowId": "04945f42-acde-46d1-a6b2-423e9b110b78",
  "workflowName": "Shipping",
  "results": [
    {
      "ruleId": "b4e32715-549d-4878-9c19-e386ca44e2da",
      "ruleName": "Light parcel",
      "passed": true,
      "message": "Use standard shipping",
      "error": null
    }
  ],
  "errors": []
}
~~~

For a draft run, send `{"workflow":{"name":"Shipping","ruleIds":[...]}, "input":{"Weight":25}}` to `POST /api/workflows/evaluate`. The optional `workflow.ruleOverrides` array accepts full edited rule definitions whose IDs identify associated stored rules. Validation accepts the same optional array at the root of its workflow definition. Previews are temporary. To persist an override, update its rule through the rule API.

### Test Purchase Approval with named inputs

Create a workflow for grouped Purchase Approval. Paste this sample into **Sample input**, or build the same two groups in **Test cases**. Save them together as one case, then choose **Use in test**.

~~~json
[
  { "InputRuleName": "purchase", "Parameters": { "Amount": 800, "Currency": "CAD" } },
  { "InputRuleName": "requester", "Parameters": { "Profile": { "IsActive": true } } }
]
~~~

Use **Add rule** and **Create a rule** to start **Auto-approve active requester**. In **Properties**, select `purchase.Amount` from **Choose a sample field**, set it to **less than** `1000`, and convert that condition to an AND group. For the second comparison, choose `requester.Profile.IsActive`, select **equals**, and set the value to `true`. Set **On match** to `Auto-approve`, save the rule and workflow, and run the test. The grouped case matches. Changing `IsActive` to `false` makes the rule miss. The original Purchase Approval workflow still accepts `{"Amount":800}`.

For the API, the two comparisons have these shapes.

~~~json
{
  "logic": "and",
  "children": [
    { "inputGroup": "purchase", "field": "Amount", "type": "number", "operator": "lt", "value": 1000 },
    { "inputGroup": "requester", "field": "Profile.IsActive", "type": "boolean", "operator": "eq", "value": true }
  ]
}
~~~

Send the array as `input` when creating or evaluating a case. You can run a saved case directly with `{"testCaseId":"<case-id>"}` on a saved workflow's evaluation endpoint.

## Supported expressions and security

| Type | Operators | Example values |
| --- | --- | --- |
| `number` | `eq`, `ne`, `lt`, `lte`, `gt`, `gte` | `800`, `-1.25` |
| `string` | `eq`, `ne` | `"East"`, `""` |
| `boolean` | `eq`, `ne` | `true`, `false` |

Comparisons name either a flat input field or a field within an `inputGroup`. A named field can use up to five dot-separated path segments. Group names and segments are case-sensitive and start with an ASCII letter, followed by up to 39 ASCII letters, digits or underscores. A field needs consistent spelling and type across the workflow. Studio binds each named leaf to a typed engine parameter. Engine JSON uses `group_` followed by the length and text of each path segment, such as `group_8_purchase6_Amount`. Logical groups have the form `{"logic":"and","children":[...]}` or `{"logic":"or","children":[...]}`. A logical group has 2–12 children, a rule has at most 64 nodes across 5 levels, and a workflow can reference up to 50 unique rules. Numbers use .NET decimal semantics on the server. The visual threshold and test case editors use browser number precision when reading JSON. The API accepts full decimal values within the .NET decimal range. Strings are limited to 512 UTF-16 code units and compare case-sensitively.

Evaluation accepts a JSON object or an array of up to 32 named inputs. An object can mix flat values with named groups as properties, such as `{"Amount":800,"requester":{"Profile":{"IsActive":true}}}`. Supply all referenced fields, even when a logical group could short-circuit. Extra values are ignored. Duplicate groups or keys, missing fields, and wrong types produce explicit errors. Nested objects can contain selectable number, text, and boolean fields. Dates remain strings, and arrays cannot be traversed by a condition.

Studio accepts structured conditions only. The server validates fields and operators and escapes string literals before producing engine expressions. The API rejects unknown properties and does not accept raw lambdas, function calls, engine actions, custom types, or full engine JSON imports. The generated engine JSON is for inspection or trusted integration. Studio is intended for local development and runs without identity or access controls. Keep its HTTP listener on loopback and use sample data.

## Tests

~~~sh
dotnet build MSRulesEngine.Demo.slnx
dotnet test MSRulesEngine.Demo.slnx
~~~

The xUnit integration suite starts the Razor Pages application with isolated JSON stores. It exercises both CRUD APIs, association validation, referenced-rule protection, nested draft conditions, engine evaluation, typed input errors, concurrent writes, restart persistence, and all five Purchase Approval cases.
