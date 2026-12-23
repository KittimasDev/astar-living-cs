using AstarLiving.Api.Auth;
using AstarLiving.Api.Common;
using AstarLiving.Domain.Enums;
using AstarLiving.Shared.Api;
using AstarLiving.Shared.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AstarLiving.Api.Modules.Internal;

/// <summary>พอร์ตจาก src/modules/internal/receipt/receipt.controller.ts</summary>
[ApiController]
[Route("v1")]
[Authorize(Policy = AuthorizationPolicies.Operations)]
[Tags("Receipt (Transaction)")]
public class ReceiptController(
    ReceiptService service, PaymentService payments, ICurrentUserAccessor currentUser) : ControllerBase
{
    private readonly ReceiptService _service = service;
    private readonly ICurrentUserAccessor _currentUser = currentUser;

    /// <summary>
    /// บ้านที่ยังมีงวดค้าง สำหรับขั้นเลือกบ้านในหน้าออกใบเสร็จ
    ///
    /// ตรรกะเดียวกับ /v1/projects/:id/payments/residents?type=RECEIPT ทุกประการ
    /// ระบบเดิมแยกเป็นสองเส้นทางที่ใช้เงื่อนไขกลับด้านกัน
    ///   payments/residents  บ้านที่ยังไม่มีงวดค้าง ใช้ตอนออกใบแจ้งหนี้
    ///   receipts/residents  บ้านที่มีงวดค้าง      ใช้ตอนออกใบเสร็จ
    /// ฝั่งนี้รวมไว้เส้นเดียวแล้วแยกด้วย type แต่คงเส้นทางเดิมไว้ด้วย
    /// เพื่อให้หน้าเว็บเดิมชี้มาที่ API ตัวนี้ได้โดยไม่ต้องแก้โค้ด
    ///
    /// บังคับ type เป็น RECEIPT เสมอ ไม่รับค่าจากผู้เรียก เพราะเส้นทางนี้
    /// มีความหมายเดียว ถ้าปล่อยให้สั่งทับได้จะได้รายชื่อกลับด้านโดยไม่มีใครรู้ตัว
    /// </summary>
    [HttpGet("projects/{projectId:int}/receipts/residents")]
    public Task<ApiResponse<IReadOnlyList<ResidentBrief>>> GetResidentsWithDebt(
        int projectId, [FromQuery] PaymentFilterQuery filter, CancellationToken ct)
    {
        filter.Type = PaymentFilterType.RECEIPT;

        return payments.GetResidentsAsync(projectId, filter, ct);
    }

    /// <summary>ออกใบเสร็จรับเงินค่าส่วนกลาง</summary>
    [HttpPost("receipts")]
    public Task<ApiResponse<ReceiptResponse>> Create(
        [FromBody] CreateReceiptRequest request, CancellationToken ct) =>
        _service.CreateAsync(request, _currentUser.Require(), ct);

    /// <summary>งวดที่ยังเลือกออกใบเสร็จได้ พร้อมบอกว่าบ้านนี้เข้าเงื่อนไขส่วนลดรายปีหรือไม่</summary>
    [HttpGet("receipts/residents/{residentId:int}")]
    public Task<ApiResponse<SelectableInvoicesResponse?>> GetSelectableInvoices(
        int residentId, CancellationToken ct) =>
        _service.GetSelectableInvoicesAsync(residentId, ct);

    /// <summary>สรุปยอดก่อนออกใบเสร็จ</summary>
    [HttpPost("receipts/residents/{residentId:int}")]
    public Task<ApiResponse<ReceiptPreviewResponse?>> CalculatePreview(
        int residentId, [FromBody] CalculateReceiptPreviewRequest request, CancellationToken ct) =>
        _service.CalculatePreviewAsync(residentId, request, ct);

    /// <summary>รายการใบเสร็จของโครงการ</summary>
    [HttpGet("projects/{projectId:int}/receipts")]
    public Task<ApiResponse<IReadOnlyList<ReceiptResponse>>> FindAllByProject(
        int projectId, [FromQuery] ReceiptFilterQuery filter, CancellationToken ct) =>
        _service.FindAllByProjectAsync(projectId, filter, ct);

    [HttpGet("receipts/{id:int}")]
    public Task<ApiResponse<ReceiptResponse?>> FindOne(int id, CancellationToken ct) =>
        _service.FindOneAsync(id, ct);

    [HttpPatch("receipts/{id:int}")]
    public Task<ApiResponse<ReceiptResponse?>> Update(
        int id, [FromBody] UpdateReceiptRequest request, CancellationToken ct) =>
        _service.UpdateAsync(id, request, _currentUser.Require(), ct);

    /// <summary>ยกเลิกใบเสร็จ และคืนสถานะงวดกับใบทวงถามที่เกี่ยวข้องทั้งหมด</summary>
    [HttpPatch("receipts/rejected/{id:int}")]
    public Task<ApiResponse<ReceiptResponse?>> Reject(
        int id, [FromBody] RejectReceiptRequest request, CancellationToken ct) =>
        _service.RejectAsync(id, request, _currentUser.Require(), ct);

    [HttpDelete("receipts/{id:int}")]
    public Task<ApiResponse<object>> Remove(int id, CancellationToken ct) =>
        _service.RemoveAsync(id, _currentUser.Require(), ct);
}
