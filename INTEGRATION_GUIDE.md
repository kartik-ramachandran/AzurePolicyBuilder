# APIM Policy Studio - Complete Integration Guide

## Overview

APIM Policy Studio is now a comprehensive platform combining:
- **Azure API Management Policy Management** - Visual editor, templates, validation, ARM/Bicep export
- **OpenAPI Tools** - API Builder, interactive documentation, API testing
- **AI-Powered Assistance** - GPT-powered policy generation and recommendations

## New Features Integrated from Webapp

### 1. API Builder (`/api-builder`)
Convert your webapp's `apibuilder.js` to a Vue component that provides:
- **Multi-Spec Loading**: Upload or fetch multiple OpenAPI specs
- **Endpoint Selection**: Choose specific endpoints from each spec
- **Schema Selection**: Pick which models/schemas to include
- **Compilation**: Merge selected items into a new OpenAPI spec
- **Export**: Download the compiled specification

**Use Case**: Build focused API specs from larger OpenAPI documents for specific integrations or client SDKs.

### 2. API Documentation Viewer (`/api-docs`)
Converted from `valdoc.js` to provide:
- **Interactive Rendering**: Redoc-style API documentation
- **Search**: Find endpoints and schemas quickly
- **Sidebar Navigation**: Jump to any endpoint or schema
- **Request/Response Examples**: See sample data for all operations
- **Schema Explorer**: Browse data models with examples

**Use Case**: Generate beautiful, searchable API documentation from OpenAPI specs created in API Builder.

### 3. API Tester (`/api-tester`)
Postman-like interface converted from `script.js`:
- **HTTP Methods**: Support for GET, POST, PUT, PATCH, DELETE, HEAD, OPTIONS
- **Request Builder**: Headers, body (JSON/XML/Form), authentication
- **Authentication**: Bearer tokens, API keys, Basic auth
- **Collections**: Organize requests into collections and run them all, with pass/fail checks
- **Results**: Success rate, slowest and most-failing endpoints, and past responses
- **Load test**: Many users at once, with percentiles and requests a second
- **History**: Recent requests auto-saved
- **Response Viewer**: Formatted body, headers, status, timing

**Use Case**: Test APIs during development or validate APIM policies against live endpoints.

### 4. AI Assistant (Global Component)
Integrated from `ai-service.js` throughout the app:
- **Policy Generation**: Describe requirements, get valid APIM policy XML
- **Policy Explanation**: Paste policy XML, get plain English explanation
- **Policy Improvement**: Suggest optimizations and best practices
- **Configurable**: Use Claude, OpenAI, Azure OpenAI or Ollama (Settings → AI assistant)

**Use Case**: Accelerate policy development with AI-powered code generation and recommendations.

### 5. Jobs (`/jobs`)
Slow actions run on the server and are logged with everything else people do:
- **Background work**: Leave the page and come back; it is still running or its result is waiting
- **Activity log**: Who did what, when and how it ended, with search and CSV download

**Use Case**: Start an import or a drift comparison, carry on elsewhere, and see later who did what.

## Complete Workflow Examples

### Workflow 1: API-First Development
1. **API Builder** → Upload swagger.json containing 50 endpoints
2. **API Builder** → Select only the 5 endpoints needed for mobile app
3. **API Builder** → Download focused OpenAPI spec named `mobile-api.json`
4. **API Documentation** → Upload `mobile-api.json` to generate docs
5. **Share** → Send documentation link to mobile developers

### Workflow 2: APIM Policy Development
1. **Policy Editor** → Start with blank policy or template
2. **AI Assistant** → "Generate rate limiting policy for 1000 calls per hour per subscription"
3. **Policy Editor** → Review generated XML, make adjustments
4. **Validate** → Run validation to check syntax and best practices
5. **Export** → Download as ARM template for deployment

### Workflow 3: API Testing & Policy Validation
1. **API Tester** → POST to `https://my-api.azure-api.net/users` with bearer token
2. **Test** → Send request, observe APIM policy behavior
3. **Analyze** → Check response headers for rate limit counters
4. **Iterate** → Adjust policy in Policy Editor
5. **Re-test** → Validate changes in API Tester

### Workflow 4: Complete API Project
1. **Template Library** → Browse 16+ APIM policy templates
2. **Copy Template** → Select "JWT Validation" template
3. **AI Assistant** → "Improve this policy for Azure AD B2C tokens"
4. **Policy Editor** → Implement AI suggestions
5. **Fragment Manager** → Save as reusable fragment
6. **Export** → Generate Bicep for IaC deployment
7. **API Tester** → Test with real tokens
8. **Documentation** → Upload final OpenAPI spec with policies documented

## Architecture Overview

```
frontend/
├── src/
│   ├── views/
│   │   ├── PolicyEditor.vue         # Main APIM policy editor
│   │   ├── TemplateLibrary.vue      # 16+ policy templates
│   │   ├── FragmentManager.vue      # Reusable policy fragments
│   │   ├── ApiBuilder.vue           # OpenAPI endpoint selector ✨ NEW
│   │   ├── ApiDocumentation.vue     # Interactive API docs ✨ NEW
│   │   └── ApiTester.vue            # Postman-like tester ✨ NEW
│   ├── components/
│   │   ├── MonacoEditor.vue         # Code editor component
│   │   ├── ValidationPanel.vue      # Show validation results
│   │   └── AIAssistant.vue          # AI chat interface ✨ NEW
│   ├── services/
│   │   ├── api.ts                   # Backend API client
│   │   └── ai-assistant.ts          # AI assistant client
│   └── router/
│       └── index.ts                 # All routes configured

backend/
├── ApimPolicyStudio.Api/            # Web API project
└── ApimPolicyStudio.Core/           # Business logic
    ├── Services/
    │   ├── PolicyTemplateService.cs    # 16 templates
    │   ├── PolicyValidationService.cs  # Roslyn validation
    │   ├── ArmTemplateService.cs       # ARM/Bicep export
    │   └── PolicyFragmentService.cs    # Fragment CRUD
    └── Models/                         # Data models
```

## Navigation

The app now has 8 main sections accessible from the navigation:

1. **Project Builder** (`/`) - Import OpenAPI specs or compose manually (APIs, backends, named values, products, fragments), then generate APIM projects
2. **Templates** (`/templates`) - Browse and use policy templates
3. **Policy Editor** (`/editor`) - Main policy development interface
4. **Fragments** (`/fragments`) - Manage reusable policy components
5. **API Builder** (`/api-builder`) - OpenAPI spec compiler
6. **API Docs** (`/api-docs`) - Documentation viewer
7. **API Tester** (`/api-tester`) - HTTP client
8. **Jobs** (`/jobs`) - Background work and activity log

The **AI Assistant** floats in the bottom-right corner and is available on all pages.

## Getting Started

1. **Start Backend**:
   ```powershell
   cd backend/ApimPolicyStudio.Api
   dotnet run
   ```

2. **Start Frontend**:
   ```powershell
   cd frontend
   npm run dev
   ```

3. **Configure AI Assistant** (Optional):
   - Open Settings → AI assistant
   - Pick Claude, OpenAI, Azure OpenAI or Ollama
   - Add an API key (not needed for Ollama) and choose a model
   - Test the connection, then save

4. **Explore**:
   - Visit http://localhost:5173
   - Try each section
   - Test complete workflows

## API Endpoints

**Backend runs on http://localhost:5000**

- `GET /api/templates` - List all policy templates
- `GET /api/templates/{id}` - Get a specific template
- `GET /api/templates/category/{category}` - Get templates by category
- `POST /api/validate` - Validate policy XML (including C# expressions)
- `POST /api/validate/expression` - Validate a C# expression
- `GET /api/fragments` - List all fragments
- `GET /api/fragments/{id}` - Get a specific fragment
- `POST /api/fragments` - Create new fragment
- `PUT /api/fragments/{id}` - Update a fragment
- `DELETE /api/fragments/{id}` - Delete a fragment
- `POST /api/fragments/{id}/increment-usage` - Track fragment usage
- `POST /api/export/arm` - Generate ARM template
- `POST /api/export/bicep` - Generate Bicep code
- `POST /api/project/generate` - Generate APIM project file structure
- `POST /api/project/download` - Download APIM project as ZIP
- `GET /api/jobs` - Activity log (`show`, `search`, `skip`, `take`)
- `GET /api/jobs/running` - Background jobs running now
- `GET /api/jobs/{id}` and `GET /api/jobs/{id}/result` - One job, and what its action answered
- `POST /api/jobs/{id}/cancel` - Stop a job that can be stopped
- `GET /api/jobs/export` - The log as CSV

Send the header `X-Studio-Job: 1` with a slow action to run it in the background. It answers `202` with the job. Without the header the endpoint answers when it is done, as before.

## Local Storage

The app uses browser local storage for:
- **API Tester History**: Last 50 requests
- **API Tester Collections**: Saved request collections

Test results and load test reports are kept by the studio's server (the last 1,000 results and 50 load tests). Responses are stored encrypted.

The activity log is kept by the studio's server too: the newest 20,000 entries, and the results of the newest 100 background jobs (encrypted).

AI settings are kept by the studio's server, with keys encrypted. When you use the assistant, your request and any policy you give it are sent to the provider you chose.

## Next Steps

1. **Deploy Backend** to Azure App Service
2. **Deploy Frontend** to Azure Static Web Apps
3. **Add Authentication** with Azure AD
4. **Connect to APIM** for live policy deployment
5. **Extend Templates** with organization-specific patterns

## Support

- **Frontend Issues**: Check browser console for errors
- **Backend Issues**: Check terminal output and logs
- **AI Assistant Issues**: Verify API key in settings
- **CORS Issues**: Ensure backend CORS is configured for your domain

## Summary

You now have a complete APIM Policy Studio with integrated OpenAPI tools and AI assistance. All webapp features have been successfully converted to Vue components and seamlessly integrated into the existing application.

**Total Components**: 7 views, 3 reusable components, 2 service layers  
**Total Backend Services**: 5 services, 5 controllers, 15 endpoints  
**Total Features**: Policy management + OpenAPI tools + AI assistance + HTTP testing
