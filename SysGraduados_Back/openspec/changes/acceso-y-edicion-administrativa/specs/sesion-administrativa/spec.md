# Sesión administrativa

## Purpose

Identificar al personal que administra expedientes y aplicar sus permisos en el servidor durante toda la sesión.

## ADDED Requirements

### Requirement: Aprovisionamiento del primer administrador

El sistema SHALL permitir aprovisionar una cuenta individual con el único rol inicial `Admin` mediante una operación de despliegue de confianza.

#### Scenario: Inicialización repetible

- **WHEN** se ejecuta el aprovisionamiento dos veces con el mismo usuario
- **THEN** existe una sola cuenta con rol Admin, y la segunda ejecución conserva la contraseña vigente. Las rutas públicas no permiten registrar cuentas ni asignar roles.

### Requirement: Inicio y consulta de sesión

La API SHALL aceptar usuario y contraseña en `POST /api/auth/login` y devolver en `GET /api/auth/sesion` la identidad mínima y el rol efectivos de la sesión.

#### Scenario: Acceso correcto

- **WHEN** una cuenta Admin activa presenta credenciales correctas y la prueba antifalsificación válida
- **THEN** recibe 200 y una cookie de sesión protegida. Consultar la sesión devuelve el identificador de cuenta, el usuario y el rol Admin.

#### Scenario: Acceso rechazado

- **WHEN** el usuario no existe, está desactivado o la contraseña es incorrecta
- **THEN** el login devuelve el mismo 401 genérico sin crear sesión. Al superar el límite de intentos aplicable, devuelve 429 con el tiempo de espera.

### Requirement: Autorización del lado del servidor

La API SHALL verificar una sesión vigente con rol Admin antes de leer datos internos o ejecutar un comando administrativo. Los roles presentados por el cliente se consideran datos sin autoridad.

#### Scenario: Acceso directo a una ruta privada

- **WHEN** se llama a una ruta administrativa sin sesión, con sesión vencida o con un token del antiguo operador o revisor como única credencial
- **THEN** devuelve 401 sin redirigir, revelar la existencia del expediente ni escribir datos. Una identidad autenticada que carece del rol requerido recibe 403.

#### Scenario: Lecturas públicas

- **WHEN** un visitante consulta estadísticas públicas o envía una búsqueda a `POST /api/graduados/buscar`
- **THEN** recibe la misma respuesta pública que antes, sin credenciales ni token antifalsificación.

### Requirement: Protección y terminación de la sesión

La API SHALL exigir una prueba antifalsificación para iniciar sesión y para las operaciones privadas que cambian estado, incluido el logout. Una sesión cerrada, expirada o revocada deja de autorizar operaciones.

#### Scenario: Solicitud sin prueba antifalsificación

- **WHEN** una solicitud usa una sesión Admin válida para editar o cerrar sesión pero falta la prueba antifalsificación o es inválida
- **THEN** la API devuelve 400 sin aplicar el cambio solicitado.

#### Scenario: Cierre de sesión

- **WHEN** el administrador envía `POST /api/auth/logout` con la prueba válida
- **THEN** recibe 204, la sesión queda revocada en el servidor y volver a presentar su cookie anterior devuelve 401.
