using Godot;
using System;

/// <summary>
/// Third-person character controller: WASD relative to the camera,
/// mouse-look when the pointer is captured (click to capture, Esc to
/// release), arrow keys as a fallback, wheel zoom. Flat ground only in
/// Phase 3a; the capsule is a placeholder body tinted by outfit.
/// </summary>
public partial class Player : CharacterBody3D
{
    public float Speed = 4.5f;
    public bool InputEnabled { get; set; } = true;

    private SpringArm3D _arm = null!;
    private float _yaw;
    private float _pitch = -0.4f;
    private float _distance = 6f;
    private Node3D _visual = null!;
    private StandardMaterial3D _bodyMat = null!;

    public override void _Ready()
    {
        var collision = new CollisionShape3D
        {
            Shape = new CapsuleShape3D { Radius = 0.35f, Height = 1.7f },
            Position = new Vector3(0, 0.85f, 0),
        };
        AddChild(collision);

        _visual = new Node3D();
        AddChild(_visual);
        _bodyMat = new StandardMaterial3D { AlbedoColor = new Color(0.69f, 0.23f, 0.19f) };
        _visual.AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.35f, Height = 1.35f },
            Position = new Vector3(0, 0.8f, 0),
            MaterialOverride = _bodyMat,
        });
        _visual.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.24f, Height = 0.48f },
            Position = new Vector3(0, 1.58f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.85f, 0.7f, 0.55f) },
        });

        _arm = new SpringArm3D
        {
            Position = new Vector3(0, 1.6f, 0),
            SpringLength = _distance,
            Margin = 0.3f,
        };
        _arm.AddChild(new Camera3D { Fov = 65f });
        AddChild(_arm);
        _arm.Rotation = new Vector3(_pitch, 0, 0);
    }

    public void SetOutfitColor(Color color) => _bodyMat.AlbedoColor = color;

    public void TeleportTo(Vector3 position, float yaw = 0f)
    {
        _yaw = yaw;
        Rotation = new Vector3(0, _yaw, 0);
        GlobalPosition = position;
        Velocity = Vector3.Zero;
    }

    public void ReleaseMouse() => Input.MouseMode = Input.MouseModeEnum.Visible;

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouseMotion motion && Input.MouseMode == Input.MouseModeEnum.Captured && InputEnabled)
        {
            _yaw -= (float)motion.Relative.X * 0.0025f;
            _pitch = Math.Clamp(_pitch - (float)motion.Relative.Y * 0.0025f, -1.2f, 0.15f);
            Rotation = new Vector3(0, _yaw, 0);
            _arm.Rotation = new Vector3(_pitch, 0, 0);
        }
        else if (e is InputEventMouseButton button && button.Pressed && InputEnabled)
        {
            if (button.ButtonIndex == MouseButton.Left)
                Input.MouseMode = Input.MouseModeEnum.Captured;
            else if (button.ButtonIndex == MouseButton.WheelUp)
                _distance = Math.Clamp(_distance - 0.7f, 3f, 9f);
            else if (button.ButtonIndex == MouseButton.WheelDown)
                _distance = Math.Clamp(_distance + 0.7f, 3f, 9f);
            _arm.SpringLength = _distance;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        var inputDir = Vector3.Zero;
        if (InputEnabled)
        {
            if (Input.IsPhysicalKeyPressed(Key.Left)) _yaw += 2.2f * (float)delta;
            if (Input.IsPhysicalKeyPressed(Key.Right)) _yaw -= 2.2f * (float)delta;
            if (Input.IsPhysicalKeyPressed(Key.W)) inputDir.Z -= 1f;
            if (Input.IsPhysicalKeyPressed(Key.S)) inputDir.Z += 1f;
            if (Input.IsPhysicalKeyPressed(Key.A)) inputDir.X -= 1f;
            if (Input.IsPhysicalKeyPressed(Key.D)) inputDir.X += 1f;
        }
        if (Math.Abs(_yaw) > 0f) Rotation = new Vector3(0, _yaw, 0);

        var velocity = Velocity;
        if (!IsOnFloor()) velocity.Y -= 18f * (float)delta;
        else velocity.Y = -0.5f;

        if (inputDir.LengthSquared() > 0f)
        {
            var dir = (Transform.Basis * inputDir).Normalized();
            velocity.X = dir.X * Speed;
            velocity.Z = dir.Z * Speed;
            var target = MathF.Atan2(dir.X, dir.Z) + MathF.PI;
            _visual.Rotation = new Vector3(0, Mathf.LerpAngle(_visual.Rotation.Y, target, 12f * (float)delta), 0);
        }
        else
        {
            velocity.X = 0f;
            velocity.Z = 0f;
        }
        Velocity = velocity;
        MoveAndSlide();
    }
}
