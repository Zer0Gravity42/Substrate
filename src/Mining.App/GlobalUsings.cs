// WPF projects leave System.IO out of the implicit usings (Path clashes with System.Windows.Shapes.Path);
// this app never uses Shapes, so take it back.
global using System.IO;
