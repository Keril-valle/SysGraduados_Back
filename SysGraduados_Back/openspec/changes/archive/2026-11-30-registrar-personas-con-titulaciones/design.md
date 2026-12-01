# Diseño del alta administrativa

## Context

`GraduadosController` ya busca por cédula o nombre. Su respuesta incluye el identificador del expediente. `ImportacionesGraduadosController` comprueba la credencial de operador y el ETL escribe una fila a la vez mediante `dbo.etl_confirmar_fila`. La vista `dbo.estadistica_titulacion_vigente` resuelve las ofertas y alimenta tanto el buscador como las estadísticas. El PRD de Ingeniería sirve de precedente para validar los DTO en el servidor y confirmar juntos los cambios relacionados.

## Goals / Non-Goals

El límite de la transacción es la solicitud de un operador para una sola persona. La gestión de permisos por usuario, la edición del expediente, los documentos extranjeros y el formulario del frontend pertenecen a otros cambios. Los tipos de cédula admitidos en esta primera versión siguen el criterio autorizado para el histórico.

## Decisions

### Contrato para el operador

Una sola acción de escritura. Para un alta inicial, el cliente envía `persona`. Para adjuntar títulos a un expediente seleccionado, envía únicamente `idPersona` y `titulaciones`. Esto permite distinguir una alta nueva de una modificación accidental de un homónimo. Ejemplo sintético de alta en un entorno cuyo catálogo incluye la oferta `T1`:

```json
{
  "persona": {
    "cedula": "0-0123-4567",
    "nombre": "María José",
    "primerApellido": "D’Ávila"
  },
  "titulaciones": [
    { "codigoTitulo": "T1", "fechaJuramentacion": "2024-02-29" }
  ]
}
```

Respuesta 201 de ejemplo: `{"idPersona":21,"personaCreada":true,"idsTitulaciones":[84]}`. Para otro título del expediente 21, el cuerpo sería `{"idPersona":21,"titulaciones":[{"codigoTitulo":"T2","fechaJuramentacion":"2025-07-11"}]}`. El 201 de esta operación lleva `personaCreada:false`. Los identificadores de título devueltos son de eventos de titulación, en el orden del cuerpo.

| Campo | Validación en el límite HTTP |
|---|---|
| `persona.cedula` | Cadena, máximo 64 antes de normalizar. Admitir dígitos ASCII, espacios y guiones. El resultado debe contener nueve dígitos. El servidor asigna el mismo tipo configurado en `Etl:TipoIdentificacion` que el ETL. |
| `nombre`, `primerApellido`, `segundoApellido` | Normalizar Unicode NFC y espacios internos y externos. Admitir letras Unicode y sus marcas combinantes. Espacio, guion y apóstrofo recto o tipográfico separan grupos de letras. Rechazar controles antes de normalizar y cadenas de solo separadores. Máximo 256 unidades UTF-16 por campo después de normalizar. Segundo apellido opcional. |
| `correoElectronico`, `telefonos` | Opcionales. Validar el correo como una sola dirección sin nombre de presentación, máximo 256. Aceptar hasta tres teléfonos como en el Excel. Cada entrada tiene hasta 64 caracteres, conserva un posible `+` inicial y admite los separadores de presentación del ETL. Validar 1–63 dígitos después de normalizar y deduplicar. |
| `carnet`, `sexoRegistrado`, `codigoPais` | Opcionales. Carné como texto simple de hasta 256, libre de controles y marcado. Para el alta inicial se proponen `M`, `F` o ausencia de dato para sexo registrado. Validar país contra `dbo.pais` (código de hasta 64). Conservar valores históricos al adjuntar por ID. |
| `titulaciones[]` | Entre 1 y 20 objetos. Cada código es texto de hasta 64 y debe existir en `dbo.oferta_titulo`. Dos ofertas en campus distintos pueden compartir el título académico. El servidor deriva campus, carrera y grado de la oferta y asigna origen y estado. Rechazar campos de escritura no declarados, incluidos `idEstado` y `origenRegistro`, con 400. |

Usar `ValidationProblemDetails` con nombres públicos de los campos e índices de base cero. Los conflictos llevan `ProblemDetails` con un código estable. En `persona_existente`, incluir el identificador solo al operador autorizado. La falta de configuración del tipo o del estado VIGENTE impide completar el alta y se comunica como 503. El permiso de escritura se comprueba antes de examinar los datos del expediente, con el mismo criterio de `Etl:TokenOperador`. El buscador público conserva su contrato.

### Fechas, horas y texto seguro

`fecha_juramentacion` es `date` en SQL Server. Recibir exclusivamente una fecha ISO completa, convertirla en .NET a `DateOnly` y enlazarla con tipo SQL `date`. Si el proveedor necesita `DateTime` en el parámetro, construirlo a medianoche a partir de la fecha y fijar el tipo SQL. Esto evita que la configuración regional, el idioma de SQL Server o una conversión UTC muevan la graduación de día. La comparación con «hoy» usa el reloj del servidor y la zona de Costa Rica. Probar con reloj fijo en el instante en que UTC y Costa Rica tienen días distintos. Los tiempos técnicos para medir latencia se obtienen de un reloj monotónico.

En el límite de entrada se validan los campos según su significado. En la persistencia, usar parámetros Dapper tipados, también para textos legítimos con apóstrofo. El JSON usa la codificación estándar del framework. Los consumidores web deben presentar los nombres como texto al incorporarlos a HTML. Aplicar esta separación también a los nombres históricos, que llegaron por otro canal. Los errores de model binding y los logs deben omitir los valores rechazados y los datos personales.

### Transacción y convivencia con Excel

Mantener CQRS sencillo: un controlador recibe el DTO, un manejador de comando por solicitud valida y ejecuta el alta mediante Dapper y SQL Server. Reutilizar la apertura de conexiones y la comprobación de permiso actuales. El caso de escritura no necesita un bus ni una llamada HTTP interna al buscador.

1. Verificar la estructura e identidad del destino y validar todas las entradas antes de insertar. Dentro de una sola conexión y transacción, resolver las ofertas, el país opcional y el estado VIGENTE.
2. Para un alta inicial, buscar por la clave única de `dbo.persona(tipo_identificacion, numero_identificacion)` con bloqueo de actualización y de rango, compatible con el ETL. Si ya existe, devolver el conflicto incluso si los nombres difieren. Para un ID existente, resolver su identidad y coordinar el bloqueo sobre la misma clave durante la operación.
3. Resolver los códigos a sus ofertas usando la intercalación del catálogo. Detectar repeticiones internas después de esa resolución y comprobar todos los eventos, incluidos los anulados y pendientes, por `(id_persona, codigo_titulo, fecha_juramentacion)`. Mantener los bloqueos hasta confirmar y adquirirlos en orden estable. La revisión ETL puede autorizar eventos coincidentes, por lo que un índice único global rompería una operación existente. Usar el índice no único `IX_titulacion_evento`.
4. Insertar la persona y sus contactos solo en el modo de alta inicial. Insertar las titulaciones como `manual`, capturar sus ID y asociarlos con su posición de entrada. Devolver 201 después del commit. Cualquier error revierte la solicitud completa. Los lotes de Excel y `registro_origen` siguen describiendo exclusivamente filas importadas.
5. Propagar la cancelación antes de confirmar. Una respuesta perdida después del commit produce un resultado incierto para el cliente: el operador puede comprobarlo mediante el buscador y un reenvío devuelve un conflicto sin duplicar. El rollback y la liberación de la conexión deben poder terminar aunque el cliente ya se haya desconectado.

### Medición de referencia y aceptación

El 30 de noviembre de 2026 se midieron dos lecturas sobre `SysGraduados` en LocalDB, con **4.420 personas y 5.986 titulaciones**. Una conexión ADO.NET local ya abierta, una clave existente tomada del primer evento por ID, parámetros con los tipos y longitudes del esquema, cinco ejecuciones de calentamiento y cien mediciones secuenciales por consulta. Se cronometró `ExecuteScalar` desde el cliente. Cada muestra verificó al menos una coincidencia. La mediana usa las posiciones 50 y 51 y el p95 la posición 95.

| Lectura SQL por igualdad, con `COUNT_BIG(*)` | Mediana | p95 | Máximo |
|---|---:|---:|---:|
| Persona por tipo y cédula | 0,247 ms | 0,506 ms | 2,745 ms |
| Titulación por persona, oferta y fecha | 0,199 ms | 0,331 ms | 0,611 ms |

Estas lecturas cuantifican el costo de buscar claves con conexión caliente. La medición de escritura incluirá HTTP, autorización, validación, bloqueos, inserciones y commit. La suite actual del backend pasó 13 de 13 pruebas en 9 s en esta revisión, incluido el E2E con base temporal y la lectura del Excel.

**Protocolo para el endpoint implementado**

- Usar Kestrel en Release, cliente HTTP reutilizado y SQL Server LocalDB o Docker en la misma máquina. Precargar una base desechable con al menos 4.420 personas y 5.986 eventos sintéticos. Registrar equipo, versiones, volumen, concurrencia y fecha. Calentar con 10 solicitudes y medir 100 por escenario.
- Separar persona nueva con un título, persona existente con un título, alta con veinte eventos distintos y conflicto 409. Usar identidades y eventos distintos por muestra exitosa. Verificar códigos y variación exacta de filas. Objetivos de p95 propuestos en serie: hasta 250 ms para un título en ambos modos y 500 ms para veinte. Registrar p50, p95, máximo y solicitudes/s por escenario.
- Repetir a concurrencia 8 con claves independientes y comprobar una carrera dirigida sobre la misma identidad/evento. Informar latencias, rendimiento y conflictos esperados por separado. Exigir cero duplicados, escrituras parciales o errores 5xx. Comparar resultados de ejecución con los objetivos antes de hacer ajustes. Conservar los resultados de referencia en el repo del backend.
- Si la escritura supera el presupuesto, medir duración SQL, esperas, lecturas lógicas y planes reales antes de cambiar índices. Cualquier migración justificada se prepara en el repositorio `bd`.

## Risks / Trade-offs

- **Oferta equivocada entre sedes.** Validar por código de oferta y comprobar en el E2E dos ofertas con el mismo título y unidades diferentes.
- **Candados en escrituras simultáneas.** Usar las claves e índices actuales y probar solicitudes manuales simultáneas y una importación concurrente. El ETL conserva su revisión de coincidencias.
- **Credencial de operador compartida.** Permite autorizar el alta y marcarla como manual. La atribución a un funcionario individual requiere una identidad individual y queda para el flujo institucional de acceso.

## Migration Plan

El diseño usa las tablas y los índices presentes en los scripts 001–010. Al implementar, comprobar primero el comando en una base desechable y luego el contrato público de lectura. Revertir la versión del backend deshabilita la nueva ruta. Las titulaciones manuales que ya se hayan confirmado seguirán siendo expedientes válidos.
