# Biblioteca de widgets

La **Biblioteca de widgets** reúne los complementos instalados en Desk Bars. Puedes buscar por nombre, descripción, categoría o archivo de origen. La biblioteca muestra cuáles están activos y en cuántas barras se usan.

## Disponibilidad y asignaciones

- Para habilitar o deshabilitar un widget en toda la aplicación, abre la **Biblioteca de widgets** y cambia el interruptor **Activo**. Desactivar un widget lo retira de las barras visibles y conserva sus asignaciones.
- Para usar un widget en una barra, selecciona la barra en **Tus barras**, abre **Widgets** y actívalo o agrega una instancia, según el tipo de widget. La biblioteca controla la disponibilidad general y cada barra conserva sus propias asignaciones.
- En **Widgets**, usa **Reordenar en la barra** para cambiar el orden. Puedes arrastrar los elementos o seleccionar su control de reordenación y usar las flechas arriba y abajo.
- Cuando una ficha lo permita, ajusta su escala y su ancho en **Widgets**. Para cambiar la escala de toda la barra, abre **Disposición → Posición y tamaño**.

## Configuración

Si un widget muestra un engranaje en la biblioteca, ábrelo para editar su configuración general. Cuando un widget admita instancias, sus ajustes por instancia se editan desde **Widgets** en la barra correspondiente. Los campos disponibles dependen de cada complemento.

## Archivos y extensiones

En la biblioteca, **Abrir carpeta** lleva a `Widgets` junto al ejecutable que estás usando. Coloca allí el complemento y sus recursos siguiendo las instrucciones de su documentación. La biblioteca vuelve a examinar esa carpeta mientras Desk Bars está en ejecución.

**Editar código** abre los archivos editables que ofrecen esa acción. **Nuevo widget** crea un archivo C# en la carpeta. Si la biblioteca informa un error de carga, revisa el archivo y el detalle del mensaje. Para desarrollar una extensión, consulta la [guía de desarrollo](development.md#contrato-de-las-extensiones).

Consulta el [README de cada widget incluido](../Widgets/docs/) para conocer sus ajustes, fuentes y estados de lectura.
