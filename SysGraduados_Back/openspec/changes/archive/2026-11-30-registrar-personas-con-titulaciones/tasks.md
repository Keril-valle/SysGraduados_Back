# Implementación y verificación

## 1. Contrato administrativo y validación

- [x] 1.1 Definir los DTO de alta para persona nueva o existente, resultado y errores. Agregar pruebas xUnit para ambos destinos, ninguno, campos controlados por el servidor, elementos nulos y colecciones de 0, 1, 20 y 21 titulaciones.
- [x] 1.2 Implementar y probar las reglas de identidad con teorías xUnit. Cubrir ceros iniciales, cédula con letras, NFC y marcas combinantes, espacios compuestos, guion, apóstrofos, marcado inerte, controles, dígitos en el nombre y longitudes límite. Cubrir contactos ausentes, correo inválido, sexo registrado y deduplicación de teléfonos.
- [x] 1.3 Validar fecha civil, oferta y país. Probar 29 de febrero válido e inválido, `03/04/2025`, fecha con hora, fecha futura y «hoy» cerca de medianoche de Costa Rica. Repetir bajo culturas `es-CR` y `en-US` y dos zonas de proceso distintas. Verificar fecha SQL y mensaje con índice de titulación.

## 2. Escritura transaccional

- [x] 2.1 Implementar el manejador con Dapper, conexión compartida y transacción asíncrona. En SQL Server temporal verificar alta inicial con dos ofertas, anexión por ID a una persona importada y conservación exacta de sus contactos y datos personales.
- [x] 2.2 Detectar duplicados del cuerpo y de la base. Probar reenvío, evento de cualquier estado, cédula preexistente aun con nombres distintos, ID inexistente, estado VIGENTE sin configurar y catálogo inválido. Verificar código de respuesta y conteos antes y después de cada caso.
- [x] 2.3 Verificar rollback con un fallo inducido en la segunda inserción dentro de la base de pruebas, y cancelación antes del commit. Probar dos altas manuales iguales, dos distintas para una misma persona y la coincidencia con el ETL en ambos órdenes. Comprobar que la revisión del ETL conserva su flujo y que ningún fallo deja persona, contactos o títulos parciales.

## 3. Ruta HTTP y efectos observables

- [x] 3.1 Publicar el comando en `POST /api/graduados`, reutilizar el permiso de operador y documentar el contrato en OpenAPI y en el ejemplo HTTP del backend con datos ficticios. Verificar con `WebApplicationFactory<Program>` respuestas 201, 400, 401, 404, 409 y 503. La búsqueda y las estadísticas se siguen probando como anónimas.
- [x] 3.2 Verificar con el capturador de logs de la prueba que las respuestas de error y los diagnósticos omiten credenciales, datos personales, valores rechazados y excepciones SQL. Probar tanto errores de validación propios como errores del deserializador.
- [x] 3.3 Ejecutar el E2E HTTP → SQL Server → buscador y resumen, sobre la base temporal del fixture. Para una persona nueva con dos ofertas del mismo título en campus distintos comprobar ambos campus, incremento de dos títulos y una persona, origen manual y ausencia de filas de lote. Para un expediente ya vigente verificar incremento solo de títulos. Ejecutar además la suite de regresión completa con `dotnet test`.

## 4. Medición de la operación completa

- [x] 4.1 Crear en el backend un medidor reproducible del POST que ejecute el protocolo de `design.md` en base desechable. Verificar calentamiento, 100 muestras por combinación, carga a concurrencia 8, respuestas esperadas y conteos persistidos con identidades sintéticas.
- [x] 4.2 Registrar entorno, p50, p95, máximo, solicitudes/s, conflictos y errores por escenario. Contrastar el p95 serial con los objetivos de 250 y 500 ms. Si se exceden, contrastar planes, bloqueos y lecturas antes de proponer un índice en el repo de BD. Repetir la medición tras cualquier ajuste y adjuntar el resultado verificable.
