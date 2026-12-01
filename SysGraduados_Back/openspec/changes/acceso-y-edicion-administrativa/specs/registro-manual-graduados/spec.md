# Administración del expediente

## MODIFIED Requirements

### Requirement: Escritura autorizada

La API SHALL reservar `POST /api/graduados` al rol Admin con sesión vigente y admitir un cuerpo JSON con uno de dos destinos, `persona` nueva o `idPersona` existente, y entre 1 y 20 titulaciones.

#### Scenario: Solicitud sin permiso

- **WHEN** se omite la sesión o se presenta únicamente un token de operador o revisor
- **THEN** la API responde 401 sin consultar ni revelar la existencia de la persona y sin introducir cambios. Una sesión autenticada sin Admin recibe 403.

#### Scenario: Destino o cantidad inválidos

- **WHEN** se envían ambos destinos, ninguno, un identificador no positivo, una colección vacía, un elemento nulo o más de 20 titulaciones
- **THEN** la API devuelve 400 con el campo correspondiente.

## ADDED Requirements

### Requirement: Edición de datos personales

La API SHALL permitir a Admin leer y corregir los datos de una persona por su identificador estable. La corrección de contactos y demás campos se confirma de forma atómica, con las validaciones del registro manual.

#### Scenario: Corregir un expediente

- **WHEN** Admin corrige el nombre y los teléfonos de una persona existente con la versión vigente
- **THEN** se actualizan los datos y la versión del expediente. Se conservan el ID de la persona, sus títulos y su procedencia.

#### Scenario: Identidad duplicada

- **WHEN** la cédula corregida coincide con otra persona del mismo tipo
- **THEN** la API responde 409 sin fusionar personas ni guardar cambios parciales.

### Requirement: Edición académica y trazabilidad

La API SHALL permitir a Admin corregir la oferta, la fecha de juramentación y el estado de una titulación. Cada alta y edición manual exitosa debe quedar atribuida a la cuenta autenticada.

#### Scenario: Corregir una graduación importada

- **WHEN** Admin corrige la oferta y la fecha de un evento importado
- **THEN** se conservan sus identificadores, la fila original y el vínculo al lote. El buscador y los informes reflejan los valores vigentes después de confirmar.

#### Scenario: Estado y duplicados

- **WHEN** Admin anula una titulación vigente
- **THEN** el evento se conserva en el expediente administrativo y sale de las consultas públicas de vigentes.
- **WHEN** una corrección introduce una coincidencia con otro evento de la misma persona, oferta y fecha
- **THEN** la API devuelve 409 y conserva los valores anteriores.

### Requirement: Protección frente a ediciones simultáneas

La API SHALL exigir la versión leída del recurso al editar. Un rechazo no debe registrar una modificación académica confirmada.

#### Scenario: Dos administradores editan el mismo recurso

- **WHEN** dos sesiones envían cambios basados en la misma versión
- **THEN** solo el primero se confirma. El segundo recibe 412 y puede recuperar la última versión. Si falta la precondición, recibe 428.
