# Diseño de acceso administrativo

## Context

El backend usa ASP.NET Core 10, controladores, Dapper y SQL Server. El alta ya implementa la transacción, la validación y el control de duplicados. `PermisoEtl` autentica por secretos compartidos y la revisión toma el responsable de configuración. El frontend consulta la API mediante el proxy de Vite. Al implementar, habrá que incorporar las rutas de sesión y administración al proxy cuando se conecte la pantalla.

## Goals / Non-Goals

Este cambio entrega el contrato de login, los permisos del único rol inicial y las operaciones de creación y edición en la API. Se podrán aprovisionar varias cuentas individuales con el mismo rol. La interfaz de gestión de cuentas, las pantallas de edición, la eliminación física y la gestión de catálogos requieren alcance propio.

## Decisions

### Sesión para el cliente web

Usar autenticación por cookies de ASP.NET Core, `PasswordHasher<TUser>` para contraseña y una política que exija el rol `Admin`. Registrar autenticación antes de autorización. Usar consultas Dapper parametrizadas para cuentas y sesiones. La cookie solo transporta la referencia protegida a la sesión mediante el almacén de tickets del framework. SQL Server conserva su vigencia y permite revocarla inmediatamente. Publicar bajo HTTPS y el mismo origen que el frontend, con cookie `HttpOnly`, `Secure`, `SameSite=Lax` y ruta coherente con la API. Persistir y proteger las claves de Data Protection del despliegue.

| Método y ruta | Contrato previsto |
|---|---|
| `GET /api/auth/csrf` | Entrega la prueba antifalsificación para la identidad actual y establece la cookie asociada. Consumir antes del login y renovar la prueba después de cambiar de identidad. |
| `POST /api/auth/login` | JSON con `usuario` y `contrasena`, encabezado `X-CSRF-TOKEN`. Al autenticar, crear una sesión nueva y devolver la identidad mínima. Si ya hay una sesión activa, devolver 409 y requerir su cierre antes de cambiar de cuenta. |
| `GET /api/auth/sesion` | 200 con `idUsuario`, `usuario` y `rol`, o 401. |
| `POST /api/auth/logout` | Revocar la sesión actual, eliminar la cookie y devolver 204. |

Proponer ocho horas máximas por sesión, sin renovación indefinida, y 5 intentos fallidos por usuario normalizado en 15 minutos con límite adicional por origen. Aplicar respuestas indistinguibles para cuentas existentes e inexistentes, incluida la limitación. Usar el reloj del servidor en UTC. Validar CSRF en las escrituras privadas también para el multipart de Excel. Devolver 401/403 antes de validar el cuerpo o consultar datos privados. Usar `Cache-Control: no-store` en respuestas de sesión y expedientes. Excluir de diagnósticos contraseñas, hashes, cookies y pruebas CSRF.

### Alta inicial y transición

Crear en el repo de BD la siguiente migración numerada con cuentas administrativas, usuario normalizado único, hash versionado, estado activo, rol restringido a Admin, sesiones con expiración y auditoría. La cuenta administrativa es distinta de `dbo.persona`. Un comando local de despliegue crea el primer Admin con entrada secreta. Ejecutarlo nuevamente conserva la cuenta y la contraseña. Desactivar una cuenta invalida sus sesiones. Evitar credenciales por defecto, secretos en argumentos o contraseñas en scripts SQL.

Desplegar la migración, aprovisionar y verificar el primer Admin antes del cambio de autorización. Actualizar en el mismo corte los clientes internos, las pruebas, la guía de importación y el ejemplo HTTP. El alta y las seis acciones de importación pasan a la misma política. La identidad de la sesión reemplaza `Etl:NombreRevisor` para nuevas decisiones. El tipo de identificación del histórico sigue siendo configuración académica. Un rollback conserva datos, auditoría e históricos de revisión y exige controlar el acceso administrativo durante la reversión.

### Contrato de escritura y consulta

| Método y ruta | Efecto |
|---|---|
| `POST /api/graduados` | Reutilizar el alta existente de persona con 1–20 títulos o anexar títulos por `idPersona`. Mantener 201 y los conflictos documentados. |
| `GET /api/admin/personas/{id}` | Datos personales editables, teléfonos y versión de persona en ETag. |
| `GET /api/admin/personas/{id}/titulaciones` | Titulaciones del expediente en todos los estados, con identificadores para abrir el detalle. |
| `PUT /api/admin/personas/{id}` | Sustituir los datos editables y la lista de teléfonos en una transacción. Admitir nombre, apellidos, cédula, carné, sexo, país y correo. Conservar ID y tipo documental. |
| `GET /api/admin/titulaciones/{id}` | Detalle editable y ETag propio. |
| `PUT /api/admin/titulaciones/{id}` | Actualizar código de oferta, fecha ISO y estado del catálogo manteniendo persona, ID y origen. La oferta determina el campus. |

Los PUT reciben exclusivamente los campos editables. Documentar campos obligatorios y exigir la presencia explícita de los opcionales (null para vaciar) y de la lista de teléfonos ([] para vaciar). Devolver 200 con el recurso y su ETag actualizado, 400 por datos inválidos, 404 por ID ausente y 409 por conflicto de identidad o evento. Para expedientes históricos, permitir conservar literalmente valores preexistentes cuando no se modifican y validar los valores nuevos. Excluir al propio registro de los controles de duplicado y coordinar las escrituras con el ETL. Capturar en auditoría el ID de cuenta autenticado, la operación, el recurso y el instante UTC en la misma transacción. Las vistas públicas continúan contando solamente eventos vigentes.

### Concurrencia

Añadir versión de fila a persona y titulación, exponerla como ETag opaco y exigir `If-Match` en las ediciones. El reemplazo de teléfonos debe incrementar la versión de persona. Considerar también los teléfonos que agrega el ETL y probar la invalidación de una versión previa. El ETag de persona protege los datos personales y contactos editables. Cada titulación lleva su versión independiente.

## Risks / Trade-offs

- Una modificación de un evento importado puede cambiar los totales por sede o por año. Conservar el origen y probar la actualización del buscador y las estadísticas junto con la trazabilidad del lote.
- Las credenciales compartidas dejarán de servir a los clientes históricos. El ensayo de transición debe demostrar que el Admin puede importar y revisar antes del corte y que las antiguas credenciales quedan rechazadas después.
- El costo de comprobar la contraseña afecta al login. Medir login por separado del costo de comprobar la sesión y del alta transaccional. Usar la referencia existente de 250 ms p95 para un título y 500 ms para veinte en las mismas condiciones.
