# CitaMed

[![CI](https://github.com/Javierszn/CitaMed/actions/workflows/ci.yml/badge.svg)](https://github.com/Javierszn/CitaMed/actions/workflows/ci.yml)

CitaMed es una aplicación multi-tenant para consultorios médicos, dentales y clínicas pequeñas en México. Incluye un frontend Angular y una API .NET 8. Opera en MXN y usa `America/Mexico_City` para agenda, sala de espera y cortes de caja. Los instantes de auditoría, consulta y cobro se guardan en UTC.

## Vistas principales

![Resumen de la clínica en CitaMed con métricas en MXN, gráfica diaria y próximas citas](docs/screenshots/dashboard.jpg)

| Sala de espera en vivo | Caja y corte diario |
| --- | --- |
| ![Sala de espera con actualizaciones en vivo por SignalR y filtros por etapa](docs/screenshots/sala-espera.jpg) | ![Corte diario de caja con desglose por método de pago, doctor y exportaciones](docs/screenshots/caja.jpg) |

## Arquitectura

```mermaid
flowchart LR
    Portal["Angular · personal y portal de paciente"] --> Api["Api · REST y SignalR"]
    Api --> Application["Application · casos de uso, DTO y validación"]
    Application --> Domain["Domain · entidades y reglas"]
    Api --> Infrastructure["Infrastructure · EF Core, JWT, PDF y exportaciones"]
    Infrastructure --> Application
    Infrastructure --> Database[("SQL Server")]
    Tests["Tests · xUnit y WebApplicationFactory"] --> Api
    Tests --> TestDb[("SQLite o SQL Server")]
```

Los proyectos están en [backend](backend) y la solución [CitaMed.sln](CitaMed.sln) se abre desde la raíz. Las entidades de cada clínica tienen clave `(OrganizationId, Id)`, claves foráneas compuestas y filtros globales de EF Core. `Organization` es la raíz con clave `Id`. La clínica de una solicitud autenticada procede del JWT.

Las escrituras de cada clínica se serializan en SQL Server con un bloqueo explícito de transacción. La agenda aplica la regla `inicioExistente < finSolicitado && inicioSolicitado < finExistente` y mantiene un índice único filtrado de inicios activos. La operación responde `409` si el intervalo se empalma o hay un conflicto concurrente. Series contiguas comparten el límite y pueden reservarse. `Appointment` y `PaymentCharge` usan `rowversion` nativo en SQL Server y su equivalente administrado por EF Core en SQLite. [Bloqueos de aplicación en SQL Server](https://learn.microsoft.com/sql/relational-databases/system-stored-procedures/sp-getapplock-transact-sql)

## Ejecutar en local

Instala un SDK .NET **8.0.4xx** y SQL Server Express con autenticación integrada. `global.json` selecciona un SDK de esa banda con `latestPatch`. Todos los proyectos tienen destino `net8.0`. [Selección de SDK en global.json](https://learn.microsoft.com/dotnet/core/tools/global-json)

```powershell
dotnet tool restore
dotnet build
dotnet run --project backend/CitaMed.Api
```

Abre [Swagger](http://localhost:8080/swagger), [liveness](http://localhost:8080/health/live) o [readiness](http://localhost:8080/health/ready). En Visual Studio selecciona `CitaMed.Api` como proyecto de inicio. El perfil abre Swagger en el puerto 8080.

En `Development` se aplican las migraciones a `CitaMedDev` en `.\SQLEXPRESS` y se carga la clínica demo. Para otra instancia, configura `ConnectionStrings__SqlServer` o guarda `ConnectionStrings:SqlServer` con `dotnet user-secrets`. Durante el desarrollo la API genera una clave JWT temporal si falta `Jwt:SigningKey`. Para conservar sesiones al reiniciar, guarda una clave aleatoria de al menos 32 bytes como secreto local.

### Frontend Angular

Con la API en `http://localhost:8080`, abre otra terminal en la raíz. El frontend usa Angular CLI 22.3.2, componentes standalone, Tailwind CSS y el cliente SignalR 8. Usa Node.js 22.22.3+, 24.15.0+ o 26.0.0+ dentro de esas bandas. [Compatibilidad de Angular](https://angular.dev/reference/versions)

```powershell
cd frontend
npm ci
npm start
```

Entra en [CitaMed](http://localhost:4200). **Accesos rápidos de demo** rellena las credenciales de Administración, Medicina general, Recepción y Paciente. El identificador de la clínica demo viene seleccionado. Abre **Usar otra clínica** para cambiarlo. Administración abre `/dashboard`, Medicina y Recepción abren `/waiting-room` y Paciente abre `/portal`.

El proxy de Angular redirige `/api/**` y `/hubs/**` a la API local. El frontend usa rutas relativas también con Nginx. La sesión se conserva en la pestaña actual y comparte una sola renovación entre solicitudes con `401` simultáneos. La sala de espera obtiene su estado por HTTP al abrir o reconectar y escucha `WaitingRoomUpdated` por SignalR. Los filtros de etapa muestran turnos por llegar, en espera, en consulta o cerrados. La vista TV muestra turnos en espera y en consulta.

La interfaz aplica los permisos de la API. Solo el médico asignado abre notas clínicas y el portal obtiene únicamente las recetas y recibos de su titular. El historial del médico usa su agenda dentro del rango consultado. La auditoría muestra los campos y estados que devuelve la API.

La cuenta en la barra superior abre **Mi perfil**. Todos los roles pueden editar el nombre, cargar una foto JPG o PNG de hasta 2 MB y cambiar la contraseña. Cambiarla revoca todas las familias de sesión de la cuenta. Administración puede editar los datos de la clínica desde el perfil y el personal médico puede consultar su especialidad, cédula, duración de turno y tarifa.

## Clínica demo

**Clínica Médica Lomas SLP**  
**OrganizationId** `be338755-d220-4ab4-a05f-315b95d14901`  
**Contraseña de las seis cuentas** `CitaMedDemo2026!`

| Cuenta | Rol |
| --- | --- |
| `admin@citamed.test` | Admin |
| `recepcion@citamed.test` | Receptionist |
| `elena@citamed.test` | Doctor · Medicina General |
| `diego@citamed.test` | Doctor · Odontología |
| `sofia@citamed.test` | Patient · Sofía Mendoza |
| `mateo@citamed.test` | Patient · Mateo Salazar |

![Inicio de sesión de CitaMed con vista previa de agenda y accesos rápidos demo](docs/screenshots/login.jpg)

El seed de desarrollo crea cuatro pacientes, horarios con descanso, un catálogo y cuatro citas en el día local. La cita completada de Mateo incluye una consulta, una receta ficticia y un pago con tarjeta de $650 MXN. Al reiniciar, el seed conserva los registros existentes y repone la muestra del día cuando la agenda de la clínica demo está vacía y los horarios configurados la permiten.

Para autenticarte, ejecuta `POST /api/auth/login` con el `organizationId`, `email` y `password` de la cuenta. Copia `accessToken` en **Authorize** de Swagger. Guarda el `refreshToken` más reciente tras cada rotación. `POST /api/auth/refresh` y `POST /api/auth/logout` reciben `organizationId` y `refreshToken`. Reutilizar un token rotado o cerrar sesión revoca toda su familia. Cada solicitud JWT valida el estado de la clínica, el usuario y la familia.

## REST y permisos

| Ruta | Acceso y operación |
| --- | --- |
| `GET/PUT /api/organization`, `/api/users`, `GET /api/audit-logs` | Admin configura la clínica, gestiona cuentas y consulta la auditoría. |
| `/api/doctors`, `/api/doctors/{id}/schedule` | El listado de doctores está disponible para sesiones autenticadas. Admin crea y actualiza perfiles y horarios. |
| `/api/patients` | Admin y recepción dan de alta y actualizan pacientes. Los doctores consultan sus pacientes. Admin asigna la cuenta de portal al dar de alta. |
| `/api/services` | El personal consulta el catálogo. Admin lo edita. |
| `GET /api/appointments`, `GET /api/appointments/{id}` | Agenda de la clínica para Admin y recepción, agenda propia para Doctor y citas propias para Patient. |
| `GET /api/appointments/slots?doctorId=…&date=YYYY-MM-DD` | Turnos libres y ocupados. El portal reserva en turnos futuros de la cuadrícula. |
| `POST /api/appointments`, `PUT /api/appointments/{id}/reschedule` | Reserva y reprogramación dentro de los horarios, con el mismo alcance que la agenda. |
| `POST /api/appointments/{id}/{acción}` | El personal usa `confirm`, `check-in`, `cancel` y `no-show`. El médico asignado usa `start-consultation` y `complete`. |
| `GET/PUT /api/consultations/{appointmentId}` | El médico asignado accede a signos vitales, notas, diagnósticos y recetas. La escritura requiere cita en consulta o completada. |
| `GET /api/consultations/{appointmentId}/prescription-pdf` | Médico asignado y paciente titular. |
| `GET/POST /api/charges`, `POST /api/charges/{id}/pay`, `POST /api/charges/{id}/cancel` | Admin y recepción crean cargos anticipados, de consulta o de catálogo. Doctor ve sus cargos y Patient sus pagos. |
| `GET /api/charges/{id}/receipt-pdf` | Personal de caja, médico asignado y paciente titular de un cargo pagado. |
| `GET /api/cash-register/summary`, `/summary/csv`, `/summary/xlsx` | Admin y recepción consultan toda la caja. Doctor filtra a sus propios ingresos. |
| `GET /api/waiting-room`, `/hubs/waiting-room` | Sala de espera de hoy para personal de la clínica. |
| `GET /api/auth/session`, `GET/PUT /api/profile`, `PUT /api/profile/password`, `POST/GET/DELETE /api/profile/avatar` | Identidad, datos personales, contraseña y foto propia. El `POST` del avatar recibe `multipart/form-data` con el campo `file`. |
| `GET /api/dashboard/summary?from=…&to=…&doctorId=…` | Indicadores, serie diaria o mensual y próximas citas de hoy. Doctor queda filtrado a su perfil. |
| `GET /api/appointments/{id}/whatsapp`, `GET /api/clinic/contact` | El personal abre un recordatorio de una cita autorizada y el paciente puede iniciar una conversación con la clínica. WhatsApp permite enviar y responder desde su propia interfaz. |
| `GET /api/cash-register/summary/pdf` | Corte en PDF con los mismos filtros y permisos que CSV y Excel. |
| `POST /api/assistant/ask` | El personal consulta citas, huecos, sala de espera, ingresos y borradores de recordatorios. |

Los listados admiten `page` desde 1, con hasta 100 resultados por página. Las fechas de agenda y caja usan `from` y `to` en formato `YYYY-MM-DD`; se usa el día local por defecto. La caja admite `doctorId` y suma los cargos pagados por fecha local del pago, método y doctor. El CSV se exporta con BOM UTF-8. Las citas y documentos fuera del alcance del usuario devuelven `404`, y los roles sin permiso para el endpoint reciben `403`.

La auditoría registra actor, entidad, operación, instante, nombres de campos modificados y transiciones de estado. Los valores de notas, diagnósticos, recetas y datos personales quedan fuera del registro de auditoría.

El tablero admite periodos rápidos y rangos personalizados de hasta 366 días. Usa la fecha local de cita para agenda y el instante de pago convertido a la hora de Ciudad de México para ingresos. La tasa de asistencia divide las citas en espera, en consulta o completadas entre esos mismos estados más cancelaciones e inasistencias. Las citas agendadas o confirmadas sin resultado quedan fuera de la tasa. El saldo pendiente mide los cargos abiertos al consultar dentro del alcance del doctor. Los rangos de más de 31 días agrupan la gráfica por mes.

### Sala de espera en tiempo real

Conecta al hub con el JWT del personal. El cliente SignalR puede usar `accessTokenFactory`. El servidor acepta `access_token` en la ruta del hub para WebSockets y SSE. Suscríbete a `WaitingRoomUpdated` para recibir la fecha y las filas con turno, paciente, doctor, hora y estado, dentro del grupo de la clínica. El evento se envía tras confirmar la transacción. Consulta `GET /api/waiting-room` al iniciar y al reconectar para obtener el estado actual. [Autenticación de SignalR](https://learn.microsoft.com/aspnet/core/signalr/authn-and-authz)

## Docker Compose

```powershell
Copy-Item .env.example .env
# Sustituye ambos valores de .env por secretos locales.
docker compose up -d --build
docker compose ps
```

El servicio `api` espera la comprobación de salud de `sqlserver`, aplica la migración y carga la demo. `frontend` espera a que la API esté lista y sirve Angular en [localhost:4200](http://localhost:4200). Nginx resuelve rutas de la aplicación y redirige REST y SignalR a `api:8080`, incluido el transporte WebSocket. Swagger queda en [localhost:8080/swagger](http://localhost:8080/swagger). La base persiste en `citamed_sql` y las fotos privadas en `citamed_avatars`. [SQL Server en Docker](https://learn.microsoft.com/sql/linux/install-upgrade/quickstart-install-docker)

## Configurar un entorno de producción

Configura `ConnectionStrings__SqlServer`, `Jwt__SigningKey`, `Cors__Origins__0` y `Pdf__License` según el entorno. Usa TLS para la API y la conexión a SQL Server. Elige la licencia QuestPDF aplicable y rota o administra las credenciales mediante el proveedor de secretos del despliegue. [Configuración de licencia de QuestPDF](https://www.questpdf.com/license/configuration.html)

Configura `Files__AvatarRoot` como un directorio persistente y privado fuera de `wwwroot`, con permisos de lectura y escritura para la API. En local se usa `App_Data/avatars`. Comparte el mismo almacenamiento entre réplicas y respáldalo junto con SQL Server.

### Copiloto operativo

El modo local usa datos de la clínica autenticada y funciona sin credenciales externas. Al preguntar por huecos, Recepción y Administración pueden ver los primeros turnos libres del equipo o seleccionar a un médico. El personal médico consulta sus propios horarios. Si quieres un cierre redactado para los recordatorios, configura `Assistant__Provider` con `Gemini` u `OpenAI`, `Assistant__Model` con un modelo habilitado y `Assistant__ApiKey` como secreto. El proveedor recibe una instrucción fija de cortesía. CitaMed completa los datos del recordatorio localmente y usa el texto base si el proveedor falla. [Gemini API](https://ai.google.dev/api/generate-content) · [OpenAI Chat Completions](https://developers.openai.com/api/reference/resources/chat/subresources/completions/methods/create/)

Aplica la migración desde un trabajo de despliegue con permisos de esquema. La cuenta de la API debe tener acceso a los datos de la aplicación. `Database__MigrateOnStartup=true` permite aplicar migraciones desde el proceso de arranque en un despliegue de instancia única.

```powershell
dotnet tool restore
dotnet ef database update --project backend/CitaMed.Infrastructure --startup-project backend/CitaMed.Api
```

Para crear una clínica con su primer administrador en un entorno configurado, proporciona `Provision__OrganizationId`, `Provision__Name`, `Provision__ClinicAddress`, `Provision__Phone`, `Provision__AdminEmail`, `Provision__AdminName` y el secreto `Provision__AdminPassword`. `Provision__WhatsAppPhone` es opcional.

```powershell
dotnet run --project backend/CitaMed.Api --no-launch-profile -- --provision-tenant
```

El hub usa grupos locales de SignalR. Al desplegar varias réplicas, configura un servicio de escalado de SignalR o un backplane compatible para compartir eventos. Las conexiones abiertas se cierran al expirar el JWT. [Escalado de SignalR](https://learn.microsoft.com/aspnet/core/signalr/scale)

## Pruebas

```powershell
dotnet build
dotnet test
```

La suite usa SQLite temporal por defecto. Para ejecutar las mismas pruebas con SQL Server, proporciona una conexión a una instancia de **pruebas** con permiso para crear y eliminar bases. La suite crea una base aislada con nombre `CitaMedTests_<uuid>`, aplica la migración y limpia esa base al terminar.

```powershell
$env:CITAMED_TEST_SQLSERVER = 'Server=.\SQLEXPRESS;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
dotnet test
Remove-Item Env:CITAMED_TEST_SQLSERVER
```

La suite cubre agenda, zonas horarias, aislamiento multi-tenant, privacidad clínica, rotación JWT, ficheros, auditoría y WebSocket. Incluye cambios de perfil y contraseña, límites y acceso privado al avatar, métricas y alcance del tablero, WhatsApp, PDF de caja y privacidad del copiloto para Recepción.

Desde `frontend/`, ejecuta `npm test` para las pruebas de Vitest y `npm run build` para compilar la SPA de producción en `dist/citamed/browser`. Las pruebas incluyen renovación rotativa con solicitudes concurrentes, autorización por rol y el regreso desde la ruta 404.
