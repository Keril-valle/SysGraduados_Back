# Alta administrativa de personas y titulaciones

## Why

Hoy se puede importar el histórico desde Excel y buscar un expediente, pero Registro carece de una operación para inscribir una graduación individual. Una persona puede acumular varias titulaciones, incluso después de haber ingresado por el ETL.

## What Changes

- Proponer `POST /api/graduados` para que un operador dé de alta a una persona con sus titulaciones o agregue titulaciones a un expediente existente. Cada solicitud se confirma completa en una transacción.
- Aceptar nombres reales en español y otras lenguas, validar la cédula, los contactos, las ofertas académicas y la fecha civil. Informar el campo que se debe corregir.
- Identificar el origen manual y distinguir reenvíos, duplicados académicos y fallos de validación. Las altas vigentes alimentan el buscador y las estadísticas a través de la vista actual.
- Exigir pruebas unitarias, de integración con SQL Server y de extremo a extremo por HTTP. Tomar mediciones separadas de las búsquedas actuales y de la futura escritura completa.

## Capabilities

### New Capabilities

- `registro-manual-graduados` — Alta transaccional de titulaciones por un operador para un expediente nuevo o existente.

### Modified Capabilities

## Impact

El trabajo futuro se concentra en el proyecto ASP.NET Core y en `SysGraduados_Back.Tests`. Reutiliza los catálogos, las tablas de personas y titulaciones, los índices de las migraciones 001 y 002 y el permiso de operador. El panel administrativo queda para un cambio de frontend posterior.
