# RulesEngine Studio

A visual workspace and API for building, validating and testing workflows with [Microsoft RulesEngine](https://github.com/microsoft/RulesEngine).

RulesEngine Studio translates structured conditions into structured JSON expressions. Select a workflow, edit its reusable rules, supply sample input and see which rules match. The included Purchase Approval examples demonstrate routing recommendations. Studio does not collect human approvals or execute the recommended actions.

![RulesEngine studio UI](docs/Rulesengine%20editor%20UI.png)

## Tech stack

| Layer | Technology |
| --- | --- |
| Runtime and backend | .NET 10, C#, ASP.NET Core |
| Workspace | Razor Pages |
| Visual editor | Vanilla JavaScript, CSS and SVG |
| HTTP APIs | ASP.NET Core Minimal APIs |
| Rule evaluation | Microsoft RulesEngine 6.0.1 |
| Serialization and storage | System.Text.Json, local JSON file |
| Testing | xUnit, ASP.NET Core WebApplicationFactory |

## Architecture at a glance

```mermaid
flowchart TB
    subgraph Browser["Browser · Razor workspace"]
        Studio["Visual editor<br/>Rules, canvas and test panel"]
    end

    subgraph App["ASP.NET Core · Studio application"]
        API["Minimal APIs<br/>Rules · Workflows · Test cases"]
        Validate["StudioValidator<br/>Validate definitions and build expressions"]
        Evaluate["StudioEvaluator<br/>Bind typed inputs and collect results"]
        Repo["JSON repository<br/>Persist definitions and references"]

        API -->|"Validate draft"| Validate
        API -->|"Run test"| Evaluate
        API -->|"Read / write"| Repo
        Evaluate -->|"Compile workflow"| Validate
    end

    subgraph Runtime["Rule runtime"]
        Engine["Microsoft RulesEngine<br/>Parse and evaluate expressions"]
    end

    subgraph Storage["Local storage"]
        Store[("App_Data / studio.json")]
    end

    Studio -->|"JSON requests"| API
    Validate -.->|"Expression checks"| Engine
    Evaluate -->|"Execute workflow"| Engine
    Repo -->|"Atomic file replacement"| Store

    classDef browser fill:#e0f2fe,stroke:#0369a1,color:#0c4a6e,stroke-width:2px
    classDef api fill:#ede9fe,stroke:#6d28d9,color:#3b0764,stroke-width:2px
    classDef service fill:#f5f3ff,stroke:#8b5cf6,color:#3b0764
    classDef runtime fill:#dcfce7,stroke:#15803d,color:#14532d,stroke-width:2px
    classDef store fill:#fef3c7,stroke:#b45309,color:#78350f,stroke-width:2px
    class Studio browser
    class API api
    class Validate,Evaluate,Repo service
    class Engine runtime
    class Store store
```

The visual editor sends structured definitions and sample inputs to the APIs. Validation builds the engine workflow, and evaluation binds the required input values before calling RulesEngine. The repository stores reusable definitions and test cases in a local JSON file. Evaluation results return to the browser for display on the canvas.

## What you can do

- Create, edit and delete rules, workflows and reusable test cases.
- Build comparisons and nested AND/OR groups in the visual editor.
- Attach and reorder rules on the workflow canvas.
- Validate a draft and inspect the generated RulesEngine workflow JSON.
- Test saved workflows or unsaved edits with flat or named JSON inputs.
- Inspect each rule's result and highlight matching rules on the canvas.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- A modern browser
- NuGet access to restore dependencies on the first build

## Run locally

From the repository root, run

```sh
dotnet restore MSRulesEngine.Demo.slnx
dotnet run --project MSRulesEngine.Demo.csproj --launch-profile http
```

Open [http://localhost:5210](http://localhost:5210/). The HTTP launch profile binds to localhost. On first startup, Studio creates `App_Data/studio.json` and seeds the example workflows and test cases.

To use a different store, set `Studio:StoragePath` in configuration or use the `Studio__StoragePath` environment variable. Relative paths resolve from the application content root.

## Explore the workspace

1. Select **Purchase Approval** in the workflow library. Choose a rule on the canvas to edit its conditions and its **On match** and **On no match** messages in **Properties**.
2. Drag a rule from the library onto the canvas, or select **Add rule**. Reorder cards by dragging them or using the move controls in **Properties**.
3. Select **Validate** to check the draft. Open **Rules JSON** to inspect the generated engine definition.
4. Enter `{"Amount":800}` in **Sample input** and select **Run test**. Matching rules turn green. Select a result to inspect its details.
5. Select **Save rule** to persist changes to a reusable rule. Select **Save workflow** to persist workflow details and the ordered rule associations.

Select **?** to replay the guided tour. The dividers beside the library and above the test panel can be dragged or adjusted with the arrow keys. Double-click a divider to reset its size.

### Purchase Approval

The basic example uses a flat input object with the case-sensitive field `Amount`.

| Input | Matching routing recommendation |
| --- | --- |
| `{"Amount":800}` | Auto-approve |
| `{"Amount":1000}` | Manager approval required |
| `{"Amount":5000}` | Manager approval required |
| `{"Amount":10000}` | Manager approval required |
| `{"Amount":12000}` | Manager and Finance approval required |

The manager rule includes both boundary values. **Use field defaults** generates starter values such as zero for numbers. Edit the sample amount to try a different route.

### Purchase Approval decision flow

The cross-functional flow below shows how a consuming approval application could use Studio's routing recommendations.

![Purchase Approval cross-functional swimlane](docs/Purchase%20Approval%20Swimlane.svg)

Each horizontal lane owns its activities. The application sends the request to RulesEngine, receives the matching rule and determines the approval route. Requests requiring review go to the manager and, when required, Finance. The application records the outcome and makes the status available to the requester.

The human review and status updates are proposed consuming-application behavior. Studio itself evaluates rules and returns recommendations. It does not assign approvers or record human decisions.

### Named inputs and grouped conditions

Select **Purchase Approval · Finance Manager** to explore a rule with six comparisons. It requires a purchase amount above 10,000, available budget, at least two quotes and an approved vendor. It also requires either capital equipment or a cross-border purchase.

Open **Test cases** and load **Finance Manager · Capital equipment**, then select **Use in test** and **Run test**. The rule matches. Repeat with **Finance Manager · Domestic services** to see a non-match.

A named sample can also be entered as JSON

```json
[
  {
    "InputRuleName": "purchase",
    "Parameters": {
      "Amount": 12000,
      "BudgetAvailable": true,
      "QuoteCount": 2,
      "Category": "Capital equipment",
      "IsCrossBorder": false
    }
  },
  {
    "InputRuleName": "vendor",
    "Parameters": { "IsApproved": true }
  }
]
```

**Test cases** stores the whole sample as one reusable case. The condition builder can select fields from the loaded sample, including nested named fields such as `requester.Profile.IsActive`.

## How it works

| Component | Responsibility |
| --- | --- |
| `Pages/` and `wwwroot/` | Razor workspace, visual editor, test panel and browser interactions |
| `Studio/Definitions.cs` | Studio's rule, workflow, condition and test-case contracts |
| `Studio/StudioValidator.cs` | Validates definitions and generates typed RulesEngine expressions |
| `Studio/StudioEvaluator.cs` and `InputPayload.cs` | Resolve sample fields and run the generated workflow through RulesEngine |
| `Studio/StudioApi.cs` | Maps the JSON API endpoints |
| `Studio/Repository.cs` | JSON persistence, reference-safe updates and seeded examples |
| `tests/Studio.Tests/` | Integration tests for the HTTP API and persistence |

A workflow stores an ordered list of rule IDs. Studio expands those references into a RulesEngine workflow when validating or evaluating. Rules evaluate independently, so multiple rules can match. Canvas order controls the displayed and returned order and does not establish first-match routing. Updating a reusable rule affects every saved workflow that references it.

## API reference

All paths are relative to `http://localhost:5210`. Send JSON with `Content-Type: application/json` for requests with a body. Omit `id` on creation. On update, omit it or match the route ID.

### Resources

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/rules` | List rules |
| GET | `/api/rules/{id}` | Read a rule |
| POST | `/api/rules` | Create a rule |
| PUT | `/api/rules/{id}` | Replace a rule |
| DELETE | `/api/rules/{id}` | Delete an unreferenced rule |
| GET | `/api/workflows` | List workflows |
| GET | `/api/workflows/{id}` | Read a workflow |
| POST | `/api/workflows` | Create a workflow |
| PUT | `/api/workflows/{id}` | Replace workflow details and rule order |
| DELETE | `/api/workflows/{id}` | Delete a workflow |
| POST | `/api/workflows/validate` | Validate a workflow draft |
| POST | `/api/workflows/{id}/evaluate` | Evaluate a saved workflow |
| POST | `/api/workflows/evaluate` | Evaluate a workflow draft |
| GET | `/api/test-cases` | List test cases |
| GET | `/api/test-cases/{id}` | Read a test case |
| POST | `/api/test-cases` | Create a test case |
| PUT | `/api/test-cases/{id}` | Replace a test case |
| DELETE | `/api/test-cases/{id}` | Delete a test case |

### Create and validate

Send this rule to `POST /api/rules`.

```json
{
  "name": "Light parcel",
  "description": "Route parcels under 50 units of weight",
  "successEvent": "Use standard shipping",
  "errorMessage": "Check heavy parcel routing",
  "condition": {
    "field": "Weight",
    "type": "number",
    "operator": "lt",
    "value": 50
  }
}
```

Use the returned rule ID in this workflow. Send it to `POST /api/workflows/validate` for validation or `POST /api/workflows` to save it.

```json
{
  "name": "Shipping",
  "description": "Select a shipping route",
  "ruleIds": ["b4e32715-549d-4878-9c19-e386ca44e2da"]
}
```

The validation report contains `valid`, `errors`, `warnings` and `engineWorkflow`. A valid report includes the generated workflow. An empty rule list is valid with a warning. Issues include a code, path, message and, where applicable, a rule ID.

To preview edits to associated rules, include `ruleOverrides` in the draft. Each override is a full rule definition with the ID of an associated stored rule. Save rule changes separately through the rule API.

### Evaluate

Send this body to `POST /api/workflows/{id}/evaluate`, using the saved Shipping workflow ID.

```json
{ "input": { "Weight": 25 } }
```

An illustrative response

```json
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
```

For an unsaved draft, send a `workflow` object and `input` to `POST /api/workflows/evaluate`.

```json
{
  "workflow": {
    "name": "Shipping",
    "ruleIds": ["b4e32715-549d-4878-9c19-e386ca44e2da"]
  },
  "input": { "Weight": 25 }
}
```

A draft can also include `workflow.ruleOverrides`. For a saved test case, replace `input` with `"testCaseId": "<case-id>"`. Supply one or the other.

### Save a test case

Send this to `POST /api/test-cases`.

```json
{
  "name": "Light parcel sample",
  "input": { "Weight": 25 }
}
```

The `input` may also be a named-input array. Cases can be reused across workflows as long as the required fields and types match.

### Responses and errors

| Status | Meaning |
| --- | --- |
| 200 | Read, update, validation report or evaluation report |
| 201 | Created, with a Location header |
| 204 | Deleted |
| 400 | Invalid definition, malformed request or invalid evaluation input |
| 404 | Requested resource or test case not found |
| 409 | A rule is still referenced, or a rule update would invalidate a saved workflow |

A rule that does not match returns `passed: false` with its configured failure message. This is a normal evaluation result. Engine errors are reported separately on the rule result and in the report's `errors` array. Check `valid` in a validation response even when the HTTP status is 200.

## Conditions and input format

| Type | Operators | Example values |
| --- | --- | --- |
| `number` | `eq`, `ne`, `lt`, `lte`, `gt`, `gte` | `800`, `-1.25` |
| `string` | `eq`, `ne` | `"East"`, `""` |
| `boolean` | `eq`, `ne` | `true`, `false` |

A comparison names a flat field or a field within an `inputGroup`. For named inputs, fields may contain up to five dot-separated segments. Group names and field segments start with an ASCII letter and contain up to 40 ASCII letters, digits or underscores. Use consistent spelling and types across the workflow. Input field names and string comparisons are case-sensitive.

Logical groups use `logic` and `children` with 2–12 children per group. A rule supports up to 64 condition nodes across five levels. A workflow supports up to 50 unique rule references.

```json
{
  "logic": "and",
  "children": [
    { "inputGroup": "purchase", "field": "Amount", "type": "number", "operator": "lt", "value": 1000 },
    { "inputGroup": "requester", "field": "Profile.IsActive", "type": "boolean", "operator": "eq", "value": true }
  ]
}
```

Evaluation accepts a JSON object or an array of up to 32 named inputs. An object may mix flat fields and named groups, for example `{"Amount":800,"requester":{"Profile":{"IsActive":true}}}`. Provide every referenced field, even if a condition could short-circuit. Extra fields are ignored. Duplicate input keys or group names, missing fields and incorrect types produce validation errors. Arrays cannot be traversed by a condition.

Numbers use .NET decimal semantics on the server. Browser editors use JavaScript number precision, so use the API for values that require more precision. Strings are limited to 512 UTF-16 code units.

Studio generates expressions from validated conditions. Flat fields bind to parameters such as `field_Amount`. Named fields use length-prefixed segments, such as `group_8_purchase6_Amount`. Generated JSON is available for inspection and trusted integration. The API does not accept raw lambdas, engine actions, custom types or full engine JSON imports.

## Storage and security

The JSON store contains `rules`, `workflows` and `testCases`. Writes use a temporary file and atomic replacement. Mutations and reference checks are serialized within a single process. Run only one Studio process per store.

Back up the store by copying the JSON file. Stop Studio before restoring or replacing it. Invalid stored definitions cause startup to fail; restore a valid backup to recover. A store upgrade can add the Finance Manager example once to an older store.

Studio is intended for local development. It has no authentication, authorization or tenant isolation. Keep the listener on loopback and use sample data. Before exposing it to a network, add appropriate access controls, transport security, request protections and operational storage controls. Review the generated expressions and input restrictions before integrating with production systems.

## Build and test

```sh
dotnet build MSRulesEngine.Demo.slnx
dotnet test MSRulesEngine.Demo.slnx
```

The xUnit integration suite starts the application with isolated JSON stores. It covers resource CRUD, reference protection, workflow validation, draft evaluation, typed and named inputs, sample boundaries, persistence and concurrent reference updates.

## License

See [LICENSE.txt](LICENSE.txt) for the repository's MIT license text. Microsoft RulesEngine is a separate dependency with its own license. RulesEngine Studio is an independent project and is not an official Microsoft product.
