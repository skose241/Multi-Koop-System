import type { FormInstance } from 'antd';
import type { ApiError } from '../api/errors';

/** Sunucunun alan hatalarını (ör. `responsible.nationalId`) ilgili form alanlarına işler. */
export function applyFieldErrors(form: FormInstance, error: ApiError, stripPrefix?: RegExp): void {
  form.setFields(
    Object.entries(error.fieldErrors).map(([name, errors]) => ({
      name: (stripPrefix ? name.replace(stripPrefix, '') : name).split('.'),
      errors,
    })),
  );
}
