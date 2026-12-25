using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AstarLiving.Client.Services;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AstarLiving.Client.ViewModels.Dialogs;

/// <summary>ตัวเลือกสิทธิ์ผู้ใช้งานพร้อมชื่อภาษาไทยที่แสดงบนหน้าจอ</summary>
public sealed record RoleOption(string Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>ตัวเลือกโครงการที่จะผูกบัญชีผู้ใช้เข้าไว้</summary>
public sealed record ProjectOption(int Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// ฟอร์มผู้ใช้งาน — พอร์ตจาก UserFormModal.tsx
///
/// รหัสผ่านบังคับกรอกเฉพาะตอนสร้างใหม่ ตอนแก้ไขปล่อยว่างไว้แปลว่าไม่เปลี่ยน
/// เก็บเป็น SecureString จนถึงวินาทีที่ส่งขึ้นสาย เพื่อไม่ให้ค้างอยู่ในหน่วยความจำ
/// </summary>
public sealed partial class UserFormDialogViewModel : SettingsFormDialogBase
{
    private readonly int? _userId;
    private readonly IReadOnlyList<UserResponse> _existing;

    public UserFormDialogViewModel(
        ApiClient api,
        DialogService dialogs,
        FormMode mode,
        IReadOnlyList<RoleOption> roles,
        IReadOnlyList<ProjectOption> projects,
        int? projectId,
        UserResponse? user = null,
        IReadOnlyList<UserResponse>? existing = null)
        : base(api, dialogs, mode)
    {
        _existing = existing ?? [];
        Roles = roles;
        Projects = projects;
        _userId = user?.Id;

        var targetProject = user is null ? projectId : user.ProjectId;
        SelectedProject = projects.FirstOrDefault(p => p.Id == targetProject);

        if (user is null) return;

        Username = user.Username;
        FullName = user.FullName;
        Email = user.Email ?? string.Empty;
        Phone = user.Phone ?? string.Empty;
        Active = user.Active;
        SelectedRole = roles.FirstOrDefault(r => r.Value == user.Role);
    }

    public override double DialogWidth => 720;

    public override string Title => Mode switch
    {
        FormMode.Create => "เพิ่มผู้ใช้งาน",
        FormMode.Edit => "แก้ไขข้อมูลผู้ใช้งาน",
        _ => "รายละเอียดผู้ใช้งาน",
    };

    public IReadOnlyList<RoleOption> Roles { get; }

    /// <summary>
    /// โครงการที่เลือกได้
    ///
    /// ระบบเดิมบังคับให้เลือกโครงการเสมอ ของใหม่เคยผูกกับโครงการของคนที่ล็อกอินอัตโนมัติ
    /// ทำให้ผู้ดูแลระบบสร้างบัญชีให้โครงการอื่นไม่ได้เลย
    /// </summary>
    public IReadOnlyList<ProjectOption> Projects { get; }

    /// <summary>สิทธิ์ Astar ไม่ผูกกับโครงการ เว็บเดิมซ่อนช่องนี้</summary>
    public bool ShowProject => SelectedRole?.Value != "SUPERADMIN";

    /// <summary>โหมดดูรายละเอียดไม่มีช่องรหัสผ่าน</summary>
    public bool ShowPassword => Mode != FormMode.View;

    public string PasswordHint => Mode == FormMode.Edit
        ? "เว้นว่างไว้ถ้าไม่ต้องการเปลี่ยนรหัสผ่าน"
        : "กรอกรหัสผ่าน";

    public bool IsPasswordRequired => Mode == FormMode.Create;

    [ObservableProperty]
    private string _username = string.Empty;

    [ObservableProperty]
    private SecureString? _password;

    [ObservableProperty]
    private string _fullName = string.Empty;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _phone = string.Empty;

    [ObservableProperty]
    private RoleOption? _selectedRole;

    [ObservableProperty]
    private ProjectOption? _selectedProject;

    [ObservableProperty]
    private string? _usernameError;

    [ObservableProperty]
    private string? _passwordError;

    [ObservableProperty]
    private string? _fullNameError;

    [ObservableProperty]
    private string? _roleError;

    [ObservableProperty]
    private string? _projectError;

    [ObservableProperty]
    private string? _emailError;

    partial void OnUsernameChanged(string value) => UsernameError = null;

    partial void OnPasswordChanged(SecureString? value) => PasswordError = null;

    partial void OnFullNameChanged(string value) => FullNameError = null;

    partial void OnEmailChanged(string value) => EmailError = null;

    partial void OnSelectedRoleChanged(RoleOption? value)
    {
        RoleError = null;
        OnPropertyChanged(nameof(ShowProject));
    }

    partial void OnSelectedProjectChanged(ProjectOption? value) => ProjectError = null;

    protected override bool Validate()
    {
        ClearError();

        var passwordLength = Password?.Length ?? 0;

        UsernameError = string.IsNullOrWhiteSpace(Username) ? "กรุณากรอกชื่อผู้ใช้งาน" : null;
        FullNameError = string.IsNullOrWhiteSpace(FullName) ? "กรุณากรอกชื่อเต็ม" : null;
        RoleError = SelectedRole is null ? "กรุณากรอกสิทธิ์ผู้ใช้งาน" : null;
        ProjectError = ShowProject && SelectedProject is null ? "กรุณากรอกโครงการ" : null;
        EmailError = string.IsNullOrWhiteSpace(Email) ? "กรุณากรอกอีเมล" : null;
        PasswordError = IsPasswordRequired && passwordLength == 0 ? "กรุณากรอกรหัสผ่าน"
            : passwordLength is > 0 and < 6 ? "รหัสผ่านต้องมีอย่างน้อย 6 ตัวอักษร"
            : null;

        if (UsernameError is not null || FullNameError is not null || RoleError is not null
            || ProjectError is not null || EmailError is not null || PasswordError is not null)
        {
            return false;
        }

        var others = _existing.Where(u => u.Id != _userId).ToList();

        if (others.Any(u => string.Equals(u.Username.Trim(), Username.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            UsernameError = "ชื่อผู้ใช้งานนี้ถูกใช้แล้ว";
        }
        else if (others.Any(u => u.FullName.Trim() == FullName.Trim()))
        {
            FullNameError = "ชื่อเต็มนี้ถูกใช้แล้ว";
        }

        return UsernameError is null && FullNameError is null;
    }

    protected override async Task SaveAsync()
    {
        var password = Reveal(Password);

        if (Mode == FormMode.Create)
        {
            await Api.PostAsync<UserResponse>("api/v1/user", new CreateUserRequest
            {
                Username = Username.Trim(),
                PasswordHash = password,
                FullName = FullName.Trim(),
                Email = Optional(Email),
                Phone = Optional(Phone),
                Role = SelectedRole!.Value,
                ProjectId = SelectedProject?.Id,
                Active = Active,
            });
        }
        else
        {
            await Api.PatchAsync<UserResponse>($"api/v1/user/{_userId}", new UpdateUserRequest
            {
                Username = Username.Trim(),

                // ส่งไปเฉพาะตอนที่ผู้ใช้ตั้งรหัสใหม่จริง ๆ
                PasswordHash = string.IsNullOrEmpty(password) ? null : password,
                FullName = FullName.Trim(),
                Email = Optional(Email),
                Phone = Optional(Phone),
                Role = SelectedRole!.Value,
                ProjectId = SelectedProject?.Id,
                Active = Active,
            });
        }

        // ล้างเมื่อบันทึกสำเร็จเท่านั้น ถ้าล้มเหลวผู้ใช้กดบันทึกซ้ำได้โดยไม่ต้องพิมพ์ใหม่
        Password?.Dispose();
        Password = null;
    }

    private static string Reveal(SecureString? secure)
    {
        if (secure is null || secure.Length == 0) return string.Empty;

        var pointer = IntPtr.Zero;
        try
        {
            pointer = Marshal.SecureStringToGlobalAllocUnicode(secure);
            return Marshal.PtrToStringUni(pointer) ?? string.Empty;
        }
        finally
        {
            if (pointer != IntPtr.Zero) Marshal.ZeroFreeGlobalAllocUnicode(pointer);
        }
    }
}

/// <summary>ปุ่มรูปตาดูรหัสผ่าน ทำแบบเดียวกับหน้าเข้าสู่ระบบ แต่ใช้ใน DataTemplate ที่ไม่มี code-behind</summary>
public static class PasswordReveal
{
    public static readonly DependencyProperty BoxProperty = DependencyProperty.RegisterAttached(
        "Box", typeof(PasswordBox), typeof(PasswordReveal), new PropertyMetadata(null, OnBoxChanged));

    public static PasswordBox? GetBox(DependencyObject d) => (PasswordBox?)d.GetValue(BoxProperty);

    public static void SetBox(DependencyObject d, PasswordBox? value) => d.SetValue(BoxProperty, value);

    public static readonly DependencyProperty PlainProperty = DependencyProperty.RegisterAttached(
        "Plain", typeof(TextBox), typeof(PasswordReveal), new PropertyMetadata(null));

    public static TextBox? GetPlain(DependencyObject d) => (TextBox?)d.GetValue(PlainProperty);

    public static void SetPlain(DependencyObject d, TextBox? value) => d.SetValue(PlainProperty, value);

    private static void OnBoxChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ToggleButton toggle) return;

        toggle.Click -= OnClick;
        toggle.Click += OnClick;
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        var toggle = (ToggleButton)sender;
        if (GetBox(toggle) is not { } box || GetPlain(toggle) is not { } plain) return;

        var show = toggle.IsChecked == true;

        plain.TextChanged -= OnPlainChanged;

        if (show)
        {
            plain.Text = box.Password;
            SetBox(plain, box);
            plain.TextChanged += OnPlainChanged;
        }
        else
        {
            plain.Clear();
        }

        plain.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        box.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void OnPlainChanged(object sender, TextChangedEventArgs e)
    {
        var plain = (TextBox)sender;
        if (GetBox(plain) is { } box) box.Password = plain.Text;
    }
}
