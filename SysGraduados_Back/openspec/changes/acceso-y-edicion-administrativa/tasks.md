# Login y edición administrativa

## 1. Cuentas, sesiones y migración de BD

- [x] 1.1 Crear y probar en el repositorio de BD una migración para cuentas, sesiones, auditoría y versiones de edición. Verificar aplicación sobre SQL Server vacío con el esquema base y sobre una copia de prueba con datos del ETL.
- [x] 1.2 Implementar el aprovisionamiento local del primer Admin y la desactivación de cuenta. Verificar hash de contraseña, unicidad, ejecución repetida sin restablecer credenciales y revocación de sesiones activas.

## 2. Login y permisos

- [x] 2.1 Implementar las cuatro rutas de sesión, antifalsificación y límites de intentos. Probar con reloj controlado login, usuario desconocido, contraseña incorrecta, cuenta desactivada, 429, expiración, logout y reutilización de cookie revocada.
- [x] 2.2 Aplicar la política Admin al alta y a todas las acciones internas del ETL, incluidas las lecturas de lotes, conciliación, incidencias y candidatas. Obtener el responsable de revisión de la sesión. Verificar la matriz de acceso con visitante, identidad de prueba sin privilegio y Admin.
- [x] 2.3 Sustituir las credenciales compartidas en los clientes de prueba y ejemplos HTTP, documentar el arranque y el corte de permisos, y verificar que una credencial antigua sola devuelve 401. Comprobar las lecturas públicas con un cliente anónimo.

## 3. Expediente y titulaciones

- [x] 3.1 Implementar la lectura administrativa de persona, contactos, lista de títulos y detalle de una titulación con su versión. Probar expedientes manuales e importados, estados no vigentes y 404.
- [x] 3.2 Implementar la edición transaccional de persona y contactos con Dapper y las validaciones del alta. Probar corrección de cédula, duplicado, conservación de IDs, rechazo de campos ajenos y reversión ante fallos.
- [x] 3.3 Implementar correcciones de oferta, fecha y estado, y auditoría atómica para altas y ediciones. Verificar que no se reasigna la persona ni se modifica el registro de origen del Excel y que las consultas públicas reflejan la corrección.
- [x] 3.4 Verificar control de versión con dos sesiones y con contactos añadidos por ETL. Comprobar 428 cuando falta If-Match, 412 ante versión obsoleta y ausencia de cambios parciales.

## 4. Verificación integrada

- [x] 4.1 Ejecutar E2E con ASP.NET Core y SQL Server temporal: login → crear → anexar → editar → comprobar buscador y resumen → logout → rechazar nueva escritura. Capturar logs de errores para comprobar que no incluyen secretos ni datos personales.
- [x] 4.2 Ejecutar regresión y repetir las mediciones del alta con sesión Admin. Documentar entorno, muestras, mediana y p95 para login, edición y alta. Comparar el alta con los presupuestos ya aprobados e informar el costo observado de autorización.
