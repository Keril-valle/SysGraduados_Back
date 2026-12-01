# Login y administración de expedientes

## Why

Registro necesita identificar a la persona que realiza cada alta o corrección. Hoy las escrituras aceptan credenciales compartidas y el backend solo permite crear expedientes y anexar títulos.

## What Changes

- Introducir cuentas individuales con un único rol inicial, `Admin`, inicio y cierre de sesión. Una persona graduada no adquiere una cuenta por figurar en el Excel.
- **BREAKING** Reemplazar los tokens de operador y revisor en el alta y en todas las rutas internas de importación por la sesión de un administrador.
- Permitir a Admin consultar el expediente completo, crear personas con titulaciones, anexar títulos y corregir datos personales o académicos. Mantener públicas las estadísticas y la búsqueda de graduados.
- Registrar el responsable de cada modificación. Entregar el contrato HTTP para el futuro formulario de login y de edición.

## Capabilities

### New Capabilities

- `sesion-administrativa` — Credenciales, sesión, cierre de sesión y autorización por rol.

### Modified Capabilities

- `registro-manual-graduados` — Autorizar altas por sesión y permitir la edición de personas y titulaciones.
- `extraer-excel-graduados` — Autorizar importación y revisión con Admin y atribuir la revisión a la cuenta.
- `estadisticas-graduacion` — Aplicar la sesión Admin a la conciliación interna.

## Impact

El OpenSpec reside en el backend. La implementación necesitará una migración versionada en el repo de BD, cambios en ASP.NET Core y sus clientes de prueba, y ejemplos HTTP actualizados. El diseño de las pantallas administrativas queda para el frontend.
