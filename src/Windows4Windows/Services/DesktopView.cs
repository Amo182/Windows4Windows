using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Windows4Windows.Services
{
    /// <summary>Une icône du bureau Windows : sa clé (chemin du fichier, ou « ::{GUID} » pour la Corbeille…) et sa position.</summary>
    public readonly record struct DesktopIcon(string Key, int X, int Y);

    /// <summary>
    /// Accès aux vraies icônes du bureau Windows, par l'interface officielle de l'Explorateur (IFolderView) :
    /// lire leur position, les déplacer, et désactiver l'organisation automatique.
    /// Les positions sont en pixels, dans le repère de la fenêtre des icônes du bureau.
    /// Si l'Explorateur redémarre, la connexion est refaite automatiquement à l'appel suivant.
    /// </summary>
    internal sealed class DesktopView
    {
        private const uint SVGIO_ALLVIEW = 0x00000002;
        private const uint SVSI_POSITIONITEM = 0x00000080;
        private const int CSIDL_DESKTOP = 0;
        private const int SWC_DESKTOP = 8;
        private const int SWFO_NEEDDISPATCH = 1;

        /// <summary>Organisation automatique des icônes.</summary>
        public const uint FWF_AUTOARRANGE = 0x00000001;
        /// <summary>Aligner les icônes sur la grille.</summary>
        public const uint FWF_SNAPTOGRID = 0x00080000;

        private static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
        private static readonly Guid IID_IShellBrowser = new("000214E2-0000-0000-C000-000000000046");
        private static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");

        private IFolderView2? _view;

        /// <summary>Espacement des icônes (largeur et hauteur d'une case), en pixels.</summary>
        public NativeMethods.POINT Spacing()
        {
            return Call(view =>
            {
                var spacing = new NativeMethods.POINT();
                view.GetSpacing(ref spacing);
                return spacing;
            });
        }

        /// <summary>Toutes les icônes du bureau avec leur position.</summary>
        public List<DesktopIcon> Snapshot()
        {
            return Call(view =>
            {
                var result = new List<DesktopIcon>();
                view.ItemCount(SVGIO_ALLVIEW, out var count);
                for (var i = 0; i < count; i++)
                {
                    view.Item(i, out var pidl);
                    if (pidl == IntPtr.Zero)
                    {
                        continue;
                    }
                    try
                    {
                        var key = KeyOf(pidl);
                        if (key == null)
                        {
                            continue;
                        }
                        view.GetItemPosition(pidl, out var pt);
                        result.Add(new DesktopIcon(key, pt.X, pt.Y));
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(pidl);
                    }
                }
                return result;
            });
        }

        /// <summary>Déplace les icônes données (clé → position). Les clés absentes du bureau sont ignorées.</summary>
        public void SetPositions(IReadOnlyDictionary<string, NativeMethods.POINT> targets)
        {
            if (targets.Count == 0)
            {
                return;
            }
            Call(view =>
            {
                var pidls = new List<IntPtr>();
                var points = new List<NativeMethods.POINT>();
                try
                {
                    view.ItemCount(SVGIO_ALLVIEW, out var count);
                    for (var i = 0; i < count; i++)
                    {
                        view.Item(i, out var pidl);
                        if (pidl == IntPtr.Zero)
                        {
                            continue;
                        }
                        var key = KeyOf(pidl);
                        if (key != null && targets.TryGetValue(key, out var pt))
                        {
                            pidls.Add(pidl);
                            points.Add(pt);
                        }
                        else
                        {
                            Marshal.FreeCoTaskMem(pidl);
                        }
                    }
                    if (pidls.Count > 0)
                    {
                        view.SelectAndPositionItems((uint)pidls.Count, pidls.ToArray(), points.ToArray(), SVSI_POSITIONITEM);
                    }
                }
                finally
                {
                    foreach (var pidl in pidls)
                    {
                        Marshal.FreeCoTaskMem(pidl);
                    }
                }
                return 0;
            });
        }

        /// <summary>Options actuelles de la vue du bureau (organisation automatique, grille…).</summary>
        public uint GetFolderFlags() => Call(view =>
        {
            view.GetCurrentFolderFlags(out var flags);
            return flags;
        });

        /// <summary>Change les options données par <paramref name="mask"/>.</summary>
        public void SetFolderFlags(uint mask, uint flags) => Call(view =>
        {
            view.SetCurrentFolderFlags(mask, flags);
            return 0;
        });

        /// <summary>Oublie la connexion (après un redémarrage de l'Explorateur, par exemple).</summary>
        public void Reset()
        {
            if (_view != null)
            {
                try
                {
                    Marshal.ReleaseComObject(_view);
                }
                catch (Exception)
                {
                    // Déjà libérée.
                }
            }
            _view = null;
        }

        private T Call<T>(Func<IFolderView2, T> action)
        {
            try
            {
                return action(Connect());
            }
            catch (Exception ex) when (ex is COMException || ex is InvalidComObjectException || ex is InvalidCastException)
            {
                // Explorateur redémarré : on se reconnecte et on réessaie une fois.
                Reset();
                return action(Connect());
            }
        }

        private IFolderView2 Connect()
        {
            if (_view != null)
            {
                return _view;
            }
            var type = Type.GetTypeFromCLSID(CLSID_ShellWindows)
                       ?? throw new InvalidOperationException("ShellWindows indisponible");
            var shellWindows = (IShellWindows)(Activator.CreateInstance(type)
                                               ?? throw new InvalidOperationException("ShellWindows indisponible"));
            try
            {
                object location = CSIDL_DESKTOP;
                object empty = null!;
                var dispatch = shellWindows.FindWindowSW(ref location, ref empty, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH);
                var provider = (IServiceProvider)dispatch;
                var sid = SID_STopLevelBrowser;
                var iid = IID_IShellBrowser;
                provider.QueryService(ref sid, ref iid, out var browserObject);
                var browser = (IShellBrowser)browserObject;
                browser.QueryActiveShellView(out var shellView);
                _view = (IFolderView2)shellView;
                return _view;
            }
            finally
            {
                Marshal.ReleaseComObject(shellWindows);
            }
        }

        /// <summary>
        /// Clé stable d'une icône : chemin complet pour un fichier ou un dossier, « ::{GUID} » pour la Corbeille, Ce PC…
        /// (les éléments du bureau sont à la racine de l'espace de noms : leur identifiant est déjà absolu).
        /// </summary>
        private static string? KeyOf(IntPtr pidl)
        {
            if (NativeMethods.SHGetNameFromIDList(pidl, NativeMethods.SIGDN_DESKTOPABSOLUTEPARSING, out var name) != 0 ||
                name == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                return Marshal.PtrToStringUni(name);
            }
            finally
            {
                Marshal.FreeCoTaskMem(name);
            }
        }

        // --- Interfaces COM de l'Explorateur (ordre des méthodes = celui du SDK Windows) ---

        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IShellWindows
        {
            int Count { get; }
            [return: MarshalAs(UnmanagedType.IDispatch)]
            object Item([In, MarshalAs(UnmanagedType.Struct)] object index);
            [return: MarshalAs(UnmanagedType.IUnknown)]
            object _NewEnum();
            void Register();
            void RegisterPending();
            void Revoke();
            void OnNavigate();
            void OnActivated();
            [return: MarshalAs(UnmanagedType.IDispatch)]
            object FindWindowSW([In, MarshalAs(UnmanagedType.Struct)] ref object location,
                [In, MarshalAs(UnmanagedType.Struct)] ref object locationRoot,
                int windowClass, out int hwnd, int options);
        }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProvider
        {
            void QueryService(ref Guid service, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }

        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellBrowser
        {
            void GetWindow(out IntPtr hwnd);
            void ContextSensitiveHelp(int enterMode);
            void InsertMenusSB(IntPtr shared, IntPtr widths);
            void SetMenuSB(IntPtr shared, IntPtr oleMenu, IntPtr activeObject);
            void RemoveMenusSB(IntPtr shared);
            void SetStatusTextSB(IntPtr text);
            void EnableModelessSB(int enable);
            void TranslateAcceleratorSB(IntPtr msg, ushort id);
            void BrowseObject(IntPtr pidl, uint flags);
            void GetViewStateStream(uint mode, out IntPtr stream);
            void GetControlWindow(uint id, out IntPtr hwnd);
            void SendControlMsg(uint id, uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
            void QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object shellView);
            void OnViewWindowActive(IntPtr shellView);
            void SetToolbarItems(IntPtr buttons, uint count, uint flags);
        }

        [ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFolderView2
        {
            // IFolderView
            void GetCurrentViewMode(out uint mode);
            void SetCurrentViewMode(uint mode);
            void GetFolder(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object folder);
            void Item(int index, out IntPtr pidl);
            void ItemCount(uint flags, out int count);
            void Items(uint flags, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object items);
            void GetSelectionMarkedItem(out int item);
            void GetFocusedItem(out int item);
            void GetItemPosition(IntPtr pidl, out NativeMethods.POINT point);
            void GetSpacing(ref NativeMethods.POINT point);
            void GetDefaultSpacing(out NativeMethods.POINT point);
            [PreserveSig]
            int GetAutoArrange();
            void SelectItem(int item, uint flags);
            void SelectAndPositionItems(uint count,
                [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] pidls,
                [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] NativeMethods.POINT[] points,
                uint flags);

            // IFolderView2
            void SetGroupBy(IntPtr key, int ascending);
            void GetGroupBy(IntPtr key, out int ascending);
            void SetViewProperty(IntPtr pidl, IntPtr key, IntPtr value);
            void GetViewProperty(IntPtr pidl, IntPtr key, IntPtr value);
            void SetTileViewProperties(IntPtr pidl, IntPtr properties);
            void SetExtendedTileViewProperties(IntPtr pidl, IntPtr properties);
            void SetText(int type, IntPtr text);
            void SetCurrentFolderFlags(uint mask, uint flags);
            void GetCurrentFolderFlags(out uint flags);
        }
    }
}
