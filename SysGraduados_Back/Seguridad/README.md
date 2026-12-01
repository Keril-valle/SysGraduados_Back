# Acceso administrativo

## Puesta en marcha

1. Aplicá `011_acceso_administrativo.sql` y `012_auditoria_catalogos.sql` del repo de BD en la base `SysGraduados` que ya tiene las diez migraciones anteriores. En una base nueva, ejecutá los scripts en orden desde el 001.
2. Configurá `ConnectionStrings__Graduados` y `Etl__TipoIdentificacion`. En producción configurá HTTPS y mantené las claves de Data Protection en almacenamiento persistente con acceso limitado a la identidad de la aplicación. La ruta se puede configurar con `Seguridad__DirectorioClaves`.
3. Desde el directorio del backend que contiene `SysGraduados_Back.csproj`, aprovisioná la cuenta y levantá la API.

```powershell
dotnet run --launch-profile https -- --crear-admin usuario.admin
dotnet run --launch-profile https
```

El comando pide la contraseña de 15 a 256 caracteres sin mostrarla. Repetirlo con el mismo usuario conserva la cuenta y su contraseña vigente. Cada administrador puede tener su propia cuenta con el rol `Admin`. Para desactivar una cuenta y revocar sus sesiones, ejecutá `dotnet run --launch-profile https -- --desactivar-admin usuario.admin`.

Las rutas internas de alta, importación, conciliación y revisión ahora requieren una sesión Admin. Actualizá los clientes de escritura en el mismo despliegue y verificá el aprovisionamiento antes del corte. La migración conserva el contenido académico y permite mantener los datos de auditoría si se revierte la aplicación.

## Uso de la API

Guardá las cookies en el cliente HTTPS. Pedí `GET /api/auth/csrf`, enviá su valor `token` como `X-CSRF-TOKEN` a `POST /api/auth/login` y volvé a obtenerlo después de iniciar sesión. Enviá el nuevo token en cada escritura administrativa, incluso durante `POST /api/auth/logout`. `GET /api/auth/sesion` devuelve el usuario y su rol. El login devuelve 409 si la sesión ya está activa y el logout la revoca. El vencimiento es de ocho horas.

Las rutas privadas devuelven 401 si falta una sesión válida y 403 si la identidad carece de permisos. En login se permiten cinco intentos fallidos por usuario en 15 minutos, con un límite adicional de 60 solicitudes por origen en esa ventana. El 429 informa la espera mediante `Retry-After`.

- `POST /api/graduados` crea la persona con sus títulos o agrega títulos por `idPersona`.
- `GET /api/admin/personas/{id}` devuelve los campos editables y su `ETag`. `GET /api/admin/personas/{id}/titulaciones` lista todos los estados del expediente.
- `GET /api/admin/titulaciones/{id}` devuelve el código de oferta, la fecha, el estado y el `ETag` de ese título.
- Los `PUT` de persona y titulación requieren el `ETag` exacto en `If-Match`. Enviar todos los campos editables. Usar `null` para vaciar un campo opcional y `[]` para vaciar los teléfonos. Si falta `If-Match`, se devuelve 428. Si el recurso cambió, se devuelve 412.
- `POST /api/graduados/buscar` y `GET /api/estadisticas/*` se pueden probar con un cliente anónimo.

El archivo [SysGraduados_Back.http](../SysGraduados_Back.http) contiene ejemplos con datos ficticios. Usá una configuración local del cliente HTTP para las credenciales reales.

## Verificación y rendimiento

Medido el 30 de noviembre de 2026 en HTTPS local, Windows 10.0.26200, 22 CPU lógicas, .NET 10.0.15 Release, Kestrel y SQL Server LocalDB 17.0.4025.3. El medidor arranca con 4.420 personas y 5.986 títulos sintéticos. Usa 10 solicitudes de calentamiento por escenario y comprueba códigos y conteos en BD.

| Escenario | Solicitudes simultáneas | Muestras | Mediana (ms) | p95 (ms) | Máximo (ms) | Solicitudes/s |
|---|---:|---:|---:|---:|---:|---:|
| Login | 1 | 30 | 61,01 | 74,56 | | |
| Consultar sesión | 1 | 30 | 1,20 | 1,80 | | |
| Editar persona | 1 | 30 | 4,04 | 5,84 | | |
| Persona nueva con 1 título | 1 | 100 | 3,82 | 5,81 | 15,62 | 236,4 |
| Persona existente con 1 título | 1 | 100 | 3,16 | 3,99 | 4,86 | 302,9 |
| Persona nueva con 20 títulos | 1 | 100 | 16,74 | 20,00 | 38,48 | 58,1 |
| Conflicto por titulación duplicada | 1 | 100 | 2,39 | 3,00 | 3,70 | 404,4 |
| Persona nueva con 1 título | 8 | 100 | 17,60 | 22,32 | 37,62 | 438,7 |
| Persona existente con 1 título | 8 | 100 | 3,58 | 6,96 | 12,46 | 1.817,6 |
| Persona nueva con 20 títulos | 8 | 100 | 114,43 | 132,68 | 139,39 | 68,4 |
| Conflicto por titulación duplicada | 8 | 100 | 3,35 | 4,90 | 6,06 | 2.175,5 |

Se cumplieron los objetivos del alta en serie, de 250 ms para un título y 500 ms para veinte. La consulta de sesión mide la ruta protegida con la lectura del ticket SQL. La comparación con la referencia anterior también incluye HTTPS y la auditoría de escrituras. La base temporal quedó con 4.861 personas y 10.827 titulaciones. En la carrera de ocho solicitudes sobre una sola cédula se confirmó un alta y se devolvieron siete conflictos. Pasaron las 46 pruebas funcionales y la prueba de medición.

Para reproducir las pruebas de SQL, configurar `ETL_TEST_SQL` y `ETL_TEST_SCRIPTS`. Con `ALTA_MEDIR=1` se habilita el medidor de HTTPS. Los comandos y requisitos de la base temporal se detallan en la [guía de registro](../Graduados/README.md).
